using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using Requestarr.Core.Users;

namespace Requestarr.Core.SeriesFixes
{
    // A ready fix for a title its app grabs wrong (a name clash pulls in another title's releases): release terms for that
    // title alone, found by its own ID (TheTVDB's for a show, TMDB's for a movie), never its name. Fixes ship with
    // Requestarr (ShippedFixes); nothing is built in Sonarr or Radarr until a title with one is requested or switched on.
    // AddedId: a fix an admin added in the app before fixes shipped, kept as it was (SeriesFix), which can be removed.
    public record TitleFix(ContentType ContentType, int ExternalId, string Title, string ShortName, IReadOnlyList<string> MustContain, IReadOnlyList<string> MustNotContain, string Reason)
    {
        public int? AddedId { get; init; }

        // The app's tag a title gets the fix with, and its release profile's name ("Requestarr fix: Pokémon (1997)").
        public string TagName => $"{SeriesFixNames.TagPrefix}{ShortName}";
        public string ProfileName => $"{SeriesFixNames.ProfilePrefix}{Title}";
    }

    public static class SeriesFixNames
    {
        // Every name starts with "requestarr", as the anime tags and profiles do, so it's never mistaken for the owner's.
        public const string TagPrefix = "requestarr-fix-";
        public const string ProfilePrefix = "Requestarr fix: ";
    }

    // A show's fix an admin added in the app, before fixes shipped with Requestarr: still applied, shown on the show's
    // page, and removable there; no new ones are made.
    public class SeriesFix : ModelBase
    {
        public int TvdbId { get; set; }
        public string Series { get; set; }
        public string ShortName { get; set; }
        public List<string> MustContain { get; set; } = new();
        public List<string> MustNotContain { get; set; } = new();
        public string Reason { get; set; }

        public TitleFix ToFix() => new(ContentType.Tv, TvdbId, Series, ShortName, MustContain, MustNotContain, Reason) { AddedId = Id };
    }

    public interface ISeriesFixRepository : IBasicRepository<SeriesFix>
    {
    }

    public class SeriesFixRepository : BasicRepository<SeriesFix>, ISeriesFixRepository
    {
        public SeriesFixRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }
}
