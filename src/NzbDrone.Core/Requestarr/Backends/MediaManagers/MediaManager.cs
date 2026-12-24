using System;
using System.Collections.Generic;
using System.Linq;
using FluentValidation;
using FluentValidation.Results;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.ThingiProvider;
using Requestarr.Core.Editions;
using Requestarr.Core.Settings;
using Requestarr.Core.Users;

namespace Requestarr.Core.Backends.MediaManagers
{
    // The provider actions a media manager's settings ask for their choices, and the sections of fields for one app.
    public static class MediaManagerActions
    {
        public const string QualityProfiles = "getQualityProfiles";
        public const string RootFolders = "getRootFolders";
        public const string SeriesTypes = "getSeriesTypes";
        public const string AnimeLanguages = "getAnimeLanguages";
        public const string MetadataProfiles = "getMetadataProfiles";
        public const string SeriesFixChoices = "getSeriesFixChoices";
        public const string Versions = "getVersions";
        public const string ExtendedEpisodeChoices = "getExtendedEpisodeChoices";
        public const string SonarrSection = "sonarr";
        public const string AnimeSection = "anime";
        public const string LidarrSection = "lidarr";
        public const string SeriesFixSection = "seriesFixes";
        public const string VersionSection = "versions";
        public const string ExtendedEpisodesSection = "extendedEpisodes";
        public const string VideoUpgradesSection = "videoUpgrades";
        public const string MusicUpgradesSection = "musicUpgrades";
        public const string UpgradesSection = "upgrades";
    }

    // A Sonarr's or Radarr's Apply series fixes: the server's setting, or on or off for the connection.
    public static class SeriesFixDefaults
    {
        public const string Global = "global";
        public const string On = "on";
        public const string Off = "off";

        // The connection's own choice, or null when it follows the server's setting (anything else reads as that).
        public static bool? Choice(string setting) => setting?.Trim().ToLowerInvariant() switch
        {
            On => true,
            Off => false,
            _ => null
        };

        // The setting as it's kept: anything but on or off follows the server's setting.
        public static string Key(string setting) => Choice(setting) switch
        {
            true => On,
            false => Off,
            null => Global
        };

        // As the change record words it, in the form's words.
        public static string Words(string setting) => Choice(setting) switch
        {
            true => "On",
            false => "Off",
            null => "Global Default"
        };
    }

    // A media manager Requestarr sends requests to: Sonarr for shows, Radarr for movies, Lidarr for music, as Servarr
    // providers, as Prowlarr's applications are (Applications/IApplication).
    public interface IMediaManager : IProvider
    {
    }

    // What every media manager does, as Prowlarr's ApplicationBase: its default settings, testing the connection and
    // listing its choices, both through the settings rules the pages used (InstanceSettingsService). A provider's
    // Implementation is its class name, Sonarr, Radarr or Lidarr, the instance's type as Requestarr stored it.
    public abstract class MediaManagerBase : IMediaManager
    {
        private static readonly string[] SeriesTypeChoices = { "standard", "anime", "daily" };
        private static readonly string[] ExtendedEpisodeChoices = { ExtendedEpisodes.Replace, ExtendedEpisodes.Separate };

        // Dub first, as the owner asked, in the bot's own words (DiscordText.LanguageChoice).
        private static readonly (string Value, string Name)[] AnimeLanguageChoices =
        {
            (Anime.AnimeDefaults.DubKey, Discord.DiscordText.LanguageChoice(Requests.AnimeLanguage.Dub)),
            (Anime.AnimeDefaults.SubKey, Discord.DiscordText.LanguageChoice(Requests.AnimeLanguage.Sub))
        };

        private readonly IInstanceSettingsService _instances;
        private readonly IBackendRepository _repository;
        private readonly IConfigService _config;

        protected MediaManagerBase(IInstanceSettingsService instances, IBackendRepository repository, IConfigService config)
        {
            _instances = instances;
            _repository = repository;
            _config = config;
        }

        public string Name => GetType().Name;

        public Type ConfigContract => typeof(BackendSettings);

        public virtual ProviderMessage Message => null;

        public ProviderDefinition Definition { get; set; }

        // No address to start from: inside Requestarr's container, localhost is Requestarr itself, so Prowlarr's usual
        // localhost default could never work. A new one lets new members in without waiting for an admin.
        public IEnumerable<ProviderDefinition> DefaultDefinitions
        {
            get
            {
                yield return new BackendInstance
                {
                    Implementation = Name,
                    Settings = new BackendSettings { DefaultAccess = AccessState.AutoApprove }
                };
            }
        }

        private BackendInstance Instance => (BackendInstance)Definition;

        public ValidationResult Test()
        {
            var problem = Probe().Problem;

            return problem == null
                ? new ValidationResult()
                : new ValidationResult(new[] { new ValidationFailure(nameof(BackendSettings.Url), problem) });
        }

        // A list that needs the instance and can't load says why, under its field, never an empty list.
        public object RequestAction(string stage, IDictionary<string, string> query) => stage switch
        {
            MediaManagerActions.QualityProfiles => Options(Reached().QualityProfiles.Select(p => (p, p))),
            MediaManagerActions.RootFolders => Options(Reached().RootFolders.Select(f => (f, f))),
            MediaManagerActions.SeriesTypes => Options(SeriesTypeChoices.Select(t => (t, char.ToUpperInvariant(t[0]) + t[1..]))),
            MediaManagerActions.AnimeLanguages => Options(AnimeLanguageChoices),
            MediaManagerActions.MetadataProfiles => HintedOptions(Reached().MetadataProfiles.Select(p => (p.Name, p.Name, p.Kinds))),
            MediaManagerActions.SeriesFixChoices => Options(SeriesFixChoices()),
            MediaManagerActions.Versions => Options(EditionList.For(Name).Select(e => (e.Key, e.Name))),
            MediaManagerActions.ExtendedEpisodeChoices => Options(ExtendedEpisodeChoices.Select(c => (c, ExtendedEpisodes.Words(c)))),
            _ => null
        };

        // The first shows the server's setting it follows, as Sonarr names a choice that takes another's value.
        private IEnumerable<(string Value, string Name)> SeriesFixChoices()
        {
            yield return (SeriesFixDefaults.Global, $"Global Default ({OnOff(_config.AutoApplySeriesFixes)})");
            yield return (SeriesFixDefaults.On, OnOff(true));
            yield return (SeriesFixDefaults.Off, OnOff(false));
        }

        private static string OnOff(bool on) => on ? "On" : "Off";

        // Reaches it with the settings in the form. The form holds the saved API key unless one was typed (Servarr's
        // form fills in the key it masks), so that key is left to the settings rules, which send it only to the saved
        // address.
        private InstanceTestResult Probe()
        {
            var input = InstanceInputs.Of(Instance);
            var saved = Instance.Id > 0 ? _repository.Find(Instance.Id) : null;

            if (saved != null && input.ApiKey == saved.Config.ApiKey)
            {
                input = input with { ApiKey = null };
            }

            return _instances.TestAsync(saved?.Id, input).GetAwaiter().GetResult();
        }

        private InstanceTestResult Reached()
        {
            var probe = Probe();

            return probe.Problem == null ? probe : throw new ValidationException(new[] { new ValidationFailure(nameof(BackendSettings.Url), probe.Problem) });
        }

        // A select's choices in the shape Servarr's provider forms read.
        private static object Options(IEnumerable<(string Value, string Name)> choices) =>
            new { options = choices.Select(c => new { value = c.Value, name = c.Name }).ToList() };

        // The same with a hint beside each choice's name, as Servarr's select shows it.
        private static object HintedOptions(IEnumerable<(string Value, string Name, string Hint)> choices) =>
            new { options = choices.Select(c => new { value = c.Value, name = c.Name, hint = c.Hint }).ToList() };
    }
}
