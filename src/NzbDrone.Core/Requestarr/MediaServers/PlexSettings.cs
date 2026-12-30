using System.Collections.Generic;
using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;
using Requestarr.Core.Users;

namespace Requestarr.Core.MediaServers
{
    // A Plex connection's settings, as Servarr provider settings: each field's label and help are its translations. The
    // admin signs in with Plex in their browser (the sign-in button, Sonarr's "Authenticate with Plex.tv"), which fills in
    // the hidden sign-in; then picks one of their own servers, reached at the address Plex gives for it unless one is typed, and
    // says what each of its libraries holds.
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

        // What each library holds, set in the edit window's Libraries section (its own field, so hidden here).
        [FieldDefinition(4, Label = "PlexLibraries", Type = FieldType.Textbox, Hidden = HiddenType.Hidden)]
        public List<PlexLibrary> Libraries { get; set; } = new();

        // Members can pick a version of a movie or show. Plex lists editions only for an account with Plex Pass.
        [FieldDefinition(5, Label = "PlexEditions", Type = FieldType.Checkbox)]
        public bool Editions { get; set; }

        // Whether someone newly invited may download from the libraries. Nobody who has access already changes with it.
        [FieldDefinition(6, Label = "PlexAllowDownloads", HelpText = "PlexAllowDownloadsHelpText", Type = FieldType.Checkbox)]
        public bool AllowDownloads { get; set; }

        // Whether the signed-in account has Plex Pass, as Plex last said: read when the connection is tested or saved.
        [FieldDefinition(7, Label = "PlexPass", Type = FieldType.Checkbox, Hidden = HiddenType.Hidden)]
        public bool PlexPass { get; set; }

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

    // One of the server's libraries and what it holds: movies, TV or music, which members with access to that get shared,
    // or nothing (Type null), which nobody is shared through Requestarr. Several libraries can hold the same.
    public class PlexLibrary
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public ContentType? Type { get; set; }
    }
}
