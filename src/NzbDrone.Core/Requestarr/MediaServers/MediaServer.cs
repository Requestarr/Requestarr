using System;
using System.Collections.Generic;
using System.Linq;
using FluentValidation.Results;
using NzbDrone.Core.ThingiProvider;

namespace Requestarr.Core.MediaServers
{
    // The provider actions a media server's settings ask for: its sign-in (Servarr's OAuth input runs the first and the
    // last) and its choice of server.
    public static class MediaServerActions
    {
        public const string StartSignIn = "startOAuth";
        public const string FinishSignIn = "getOAuthToken";
        public const string Servers = "getServers";
        public const string Libraries = "getLibraries";
    }

    // A media server members are shared libraries on: Plex now, Jellyfin later, as Servarr providers. Everything
    // Requestarr does with one goes through this interface, so the pages and the wording stay the same for each.
    public interface IMediaServer : IProvider
    {
        MediaServerProvider Provider { get; }
    }

    // What every media server does, as the media managers' MediaManagerBase: its default settings and its settings typed.
    // Its Implementation is its class name (Plex), its name the same until the admin changes it.
    public abstract class MediaServerBase<TSettings> : IMediaServer
        where TSettings : IProviderConfig, new()
    {
        public string Name => GetType().Name;

        public Type ConfigContract => typeof(TSettings);

        public virtual ProviderMessage Message => null;

        public ProviderDefinition Definition { get; set; }

        public abstract MediaServerProvider Provider { get; }

        public IEnumerable<ProviderDefinition> DefaultDefinitions
        {
            get
            {
                yield return new MediaServerDefinition { Name = Name, Implementation = Name, Settings = new TSettings() };
            }
        }

        protected TSettings Settings => (TSettings)Definition.Settings;

        public abstract ValidationResult Test();

        public abstract object RequestAction(string stage, IDictionary<string, string> query);

        // A test that failed, under the field it's about.
        protected static ValidationResult Failed(string field, string problem) =>
            new(new[] { new ValidationFailure(field, problem) });

        // A select's choices in the shape Servarr's provider forms read, each with a hint beside its name.
        protected static object Options(IEnumerable<(string Value, string Name, string Hint)> choices) =>
            new { options = choices.Select(c => new { value = c.Value, name = c.Name, hint = c.Hint }).ToList() };
    }

    // A media server or its account service couldn't do what was asked; the message says why, in the admin's words.
    public class MediaServerException : Exception
    {
        public MediaServerException(string message, Exception inner = null)
            : base(message, inner)
        {
        }
    }
}
