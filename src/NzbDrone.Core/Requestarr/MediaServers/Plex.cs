using System.Collections.Generic;
using System.Linq;
using FluentValidation;
using FluentValidation.Results;

namespace Requestarr.Core.MediaServers
{
    // Plex as a media server provider. Signing in and picking a server go through Plex's account service (IPlexTv); the
    // test reaches the server picked at its address, checks it is that server, and that it takes the admin's sign-in.
    public class Plex : MediaServerBase<PlexSettings>
    {
        private readonly IPlexTv _plexTv;
        private readonly IPlexServerApi _server;

        public Plex(IPlexTv plexTv, IPlexServerApi server)
        {
            _plexTv = plexTv;
            _server = server;
        }

        public override MediaServerProvider Provider => MediaServerProvider.Plex;

        public override ValidationResult Test()
        {
            if (string.IsNullOrWhiteSpace(Settings.AuthToken))
            {
                return Failed(nameof(PlexSettings.SignIn), MediaServerText.SignInFirst);
            }

            if (string.IsNullOrWhiteSpace(Settings.ServerId))
            {
                return Failed(nameof(PlexSettings.ServerId), MediaServerText.PickServer);
            }

            try
            {
                var url = AddressOf(Settings);

                if (_server.Identity(url) != Settings.ServerId)
                {
                    return Failed(nameof(PlexSettings.Url), MediaServerText.DifferentServer(url));
                }

                _server.Sections(url, Settings.AuthToken);
                return new ValidationResult();
            }
            catch (MediaServerException ex)
            {
                return Failed(nameof(PlexSettings.Url), ex.Message);
            }
        }

        // The sign-in's two steps, as Servarr's OAuth input asks for them, and the admin's servers to pick from. A step
        // that can't be done says why, under its field.
        public override object RequestAction(string stage, IDictionary<string, string> query)
        {
            try
            {
                return stage switch
                {
                    MediaServerActions.StartSignIn => StartSignIn(Query(query, "callbackUrl")),
                    MediaServerActions.FinishSignIn => FinishSignIn(Query(query, "pinId")),
                    MediaServerActions.Servers => Options(Servers().Select(s => (s.Id, s.Name, s.Address))),
                    _ => null
                };
            }
            catch (MediaServerException ex)
            {
                throw new ValidationException(new[] { new ValidationFailure(FieldOf(stage), ex.Message) });
            }
        }

        // The address the settings give, or the one Plex's account service knows for the server picked.
        public string AddressOf(PlexSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.Url))
            {
                return settings.Url.Trim();
            }

            var server = _plexTv.Servers(settings.AuthToken).FirstOrDefault(s => s.Id == settings.ServerId);

            return server?.Address ?? throw new MediaServerException(MediaServerText.NoAddress(server?.Name ?? settings.ServerId));
        }

        private object StartSignIn(string callbackUrl)
        {
            var pin = _plexTv.CreatePin();

            return new { oauthUrl = _plexTv.SignInUrl(pin, callbackUrl), pinId = pin.Id };
        }

        // The token goes into the form's hidden sign-in field, as Servarr's OAuth input fills each field it gets back.
        private object FinishSignIn(string pinId)
        {
            var token = int.TryParse(pinId, out var id) ? _plexTv.TokenFor(id) : null;

            return token == null
                ? throw new MediaServerException(MediaServerText.SignInNotFinished)
                : new { authToken = token };
        }

        private IReadOnlyList<PlexServerChoice> Servers()
        {
            if (string.IsNullOrWhiteSpace(Settings.AuthToken))
            {
                throw new MediaServerException(MediaServerText.SignInFirst);
            }

            return _plexTv.Servers(Settings.AuthToken);
        }

        private static string Query(IDictionary<string, string> query, string key) =>
            query != null && query.TryGetValue(key, out var value) ? value : null;

        private static string FieldOf(string stage) =>
            stage == MediaServerActions.Servers ? nameof(PlexSettings.ServerId) : nameof(PlexSettings.SignIn);
    }
}
