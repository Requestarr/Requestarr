using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentValidation.Results;
using NzbDrone.Core.ThingiProvider;
using Requestarr.Core.Subtitles;

namespace Requestarr.Core.Test.Discord.Harness
{
    // The subtitle app the admin has connected: none until a test turns it on.
    public class FakeSubtitles : ISubtitleConnection
    {
        public FakeSubtitleApp Connected { get; } = new();

        // A real one, for a live check.
        public ISubtitleApp Real { get; set; }

        public bool IsConnected { get; set; }

        public ISubtitleApp App() => IsConnected ? Real ?? Connected : null;
    }

    // Remembers what it was asked for and answers with what a test says turned up.
    public class FakeSubtitleApp : ISubtitleApp
    {
        public List<SubtitleOrder> Orders { get; } = new();

        // How many of the videos asked about get each kind; all of them unless said otherwise.
        public Dictionary<SubtitleKind, int> Found { get; } = new();

        public string Problem { get; set; }

        public Exception Failure { get; set; }

        public SubtitleDefaults Defaults { get; set; } = new("en", SubtitleTypes.Full);

        public string Name => "Bazarr";

        public Type ConfigContract => typeof(BazarrSettings);

        public ProviderMessage Message => null;

        public IEnumerable<ProviderDefinition> DefaultDefinitions => Enumerable.Empty<ProviderDefinition>();

        public ProviderDefinition Definition { get; set; } = new SubtitleAppDefinition { Name = "Bazarr" };

        public Task<IReadOnlyList<SubtitleLanguage>> LanguagesAsync() =>
            Failure != null
                ? throw Failure
                : Task.FromResult<IReadOnlyList<SubtitleLanguage>>(SubtitleLanguages.Common.Concat(new SubtitleLanguage[] { new("is", "Icelandic", "ice"), new("sr", "Serbian", "srp"), new("sm", "Samoan", "smo") }).ToList());

        public Task<SubtitleOutcome> FetchAsync(SubtitleOrder order)
        {
            Orders.Add(order);

            if (Failure != null)
            {
                throw Failure;
            }

            var asked = Math.Max(order.Episodes.Count, 1);
            return Task.FromResult(new SubtitleOutcome(order.Kinds.Select(k => new SubtitleResult(k, Found.GetValueOrDefault(k, asked), asked)).ToList(), Problem));
        }

        public ValidationResult Test() => new();

        public object RequestAction(string stage, IDictionary<string, string> query) => null;
    }
}
