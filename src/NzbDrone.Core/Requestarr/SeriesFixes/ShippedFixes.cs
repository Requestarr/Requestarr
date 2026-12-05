using System.Collections.Generic;
using System.Linq;
using Requestarr.Core.Users;

namespace Requestarr.Core.SeriesFixes
{
    // The series fixes that come with Requestarr, kept here and published with each build, each with a name and a short
    // description. A fix is added for a title its app keeps grabbing wrong, once proven (an admin submits one from the
    // Series Fixes page as an issue for review); admins turn one on or off, never edit it. A movie fix is built the same
    // way in Radarr (its tags and release profiles); there are none yet.
    public static class ShippedFixes
    {
        public const int PokemonTvdbId = 76703;

        public static readonly IReadOnlyList<TitleFix> All = new[]
        {
            new TitleFix(ContentType.Tv, PokemonTvdbId, "Pokémon (1997)", "pokemon", System.Array.Empty<string>(), new[] { "Horizons" }, "Pokémon (1997): no Horizons", "Keeps Pokémon Horizons episodes out of the original series.")
        };
    }

    // Every fix Requestarr knows: the shipped ones, then those an admin added in the app before fixes shipped.
    public interface ISeriesFixCatalog
    {
        TitleFix For(ContentType type, int? externalId);
        IReadOnlyList<TitleFix> All();
    }

    public class SeriesFixCatalog : ISeriesFixCatalog
    {
        private readonly ISeriesFixRepository _added;

        public SeriesFixCatalog(ISeriesFixRepository added)
        {
            _added = added;
        }

        // The shipped list; a live check adds a temporary fix of its own.
        public IReadOnlyList<TitleFix> Shipped { get; set; } = ShippedFixes.All;

        public TitleFix For(ContentType type, int? externalId) =>
            externalId is { } id ? All().FirstOrDefault(f => f.ContentType == type && f.ExternalId == id) : null;

        public IReadOnlyList<TitleFix> All() =>
            Shipped.Concat(_added.All().Select(f => f.ToFix()).Where(f => !Shipped.Any(s => s.ContentType == f.ContentType && s.ExternalId == f.ExternalId))).ToList();
    }
}
