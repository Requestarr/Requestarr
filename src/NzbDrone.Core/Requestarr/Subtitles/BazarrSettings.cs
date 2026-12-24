using System;
using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;

namespace Requestarr.Core.Subtitles
{
    // A Bazarr connection's settings, as Servarr provider settings: each field's label is its translation.
    public class BazarrSettings : IProviderConfig
    {
        [FieldDefinition(0, Label = "BazarrAddress", Type = FieldType.Url, Placeholder = "http://bazarr:6767")]
        public string Url { get; set; }

        [FieldDefinition(1, Label = "BackendApiKey", Type = FieldType.Textbox, Privacy = PrivacyLevel.ApiKey)]
        public string ApiKey { get; set; }

        // Bazarr's two-letter code.
        [FieldDefinition(2, Label = "SubtitlesDefaultLanguage", Type = FieldType.Select, SelectOptionsProviderAction = BazarrActions.Languages)]
        public string DefaultLanguage { get; set; } = SubtitleLanguages.English;

        // One of SubtitleTypes' keys; what each means is behind the label's info icon.
        [FieldDefinition(3, Label = "SubtitlesDefaultType", Type = FieldType.Select, SelectOptionsProviderAction = BazarrActions.Types)]
        public string DefaultType { get; set; } = SubtitleTypes.Full;

        private static readonly BazarrSettingsValidator Validator = new();

        public NzbDroneValidationResult Validate() => new(Validator.Validate(this));
    }

    public class BazarrSettingsValidator : AbstractValidator<BazarrSettings>
    {
        public BazarrSettingsValidator()
        {
            RuleFor(s => s.Url).Must(IsWebAddress).WithMessage(SubtitleText.AddressNeeded);
            RuleFor(s => s.ApiKey).NotEmpty();
            RuleFor(s => s.DefaultLanguage).NotEmpty();
            RuleFor(s => s.DefaultType).Must(SubtitleTypes.IsKnown);
        }

        private static bool IsWebAddress(string url) =>
            Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps);
    }

    // The provider actions Bazarr's fields ask for their choices.
    public static class BazarrActions
    {
        public const string Languages = "getLanguages";
        public const string Types = "getTypes";
    }
}
