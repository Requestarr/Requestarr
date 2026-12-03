using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;

namespace Requestarr.Core.MediaServers
{
    // A Plex connection's settings, as Servarr provider settings: each field's label and help are its translations. The
    // admin signs in with Plex in their browser (the sign-in button, Sonarr's "Authenticate with Plex.tv"), which fills in
    // the hidden sign-in; then picks one of their own servers, whose address is filled in from Plex when left empty.
    public class PlexSettings : IProviderConfig
    {
        // The button's action, as Sonarr's PlexServerSettings.SignIn: Servarr's OAuth input runs it.
        [FieldDefinition(0, Label = "PlexSignIn", HelpText = "PlexSignInHelpText", Type = FieldType.OAuth)]
        public string SignIn { get; set; } = MediaServerActions.StartSignIn;

        // What Plex's sign-in gives Requestarr: the admin's Plex token, kept like an API key and never typed.
        [FieldDefinition(1, Label = "PlexAuthToken", Type = FieldType.Textbox, Privacy = PrivacyLevel.ApiKey, Hidden = HiddenType.Hidden)]
        public string AuthToken { get; set; }

        // The server picked, by Plex's identifier for it.
        [FieldDefinition(2, Label = "PlexServer", HelpText = "PlexServerHelpText", Type = FieldType.Select, SelectOptionsProviderAction = MediaServerActions.Servers)]
        public string ServerId { get; set; }

        // How Requestarr reaches it. Empty: the address Plex gives for the server picked.
        [FieldDefinition(3, Label = "PlexAddress", HelpText = "PlexAddressHelpText", Type = FieldType.Url, Advanced = true)]
        public string Url { get; set; }

        private static readonly PlexSettingsValidator Validator = new();

        // Checked on every save, even one that skips the test: without a sign-in and a server there's nothing to share.
        public NzbDroneValidationResult Validate() => new(Validator.Validate(this));
    }

    public class PlexSettingsValidator : AbstractValidator<PlexSettings>
    {
        public PlexSettingsValidator()
        {
            RuleFor(s => s.AuthToken).NotEmpty().WithMessage(MediaServerText.SignInFirst).OverridePropertyName(nameof(PlexSettings.SignIn));
            RuleFor(s => s.ServerId).NotEmpty().WithMessage(MediaServerText.PickServer);
        }
    }
}
