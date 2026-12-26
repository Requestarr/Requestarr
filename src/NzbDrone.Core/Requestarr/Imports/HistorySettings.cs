using NzbDrone.Core.Configuration;
using Requestarr.Core.Provisioning;

namespace Requestarr.Core.Imports
{
    // Whether imported history goes by itself in someone's new channel when they're onboarded (off unless an admin turns it
    // on). Set in the server's window under Connections, or in the
    // provisioning file.
    public interface IHistorySettings
    {
        bool WhenOnboarding { get; }

        void Apply(ImportedHistoryProvisioning provisioning);
    }

    public class HistorySettings : IHistorySettings
    {
        private readonly IConfigService _config;

        public HistorySettings(IConfigService config)
        {
            _config = config;
        }

        public bool WhenOnboarding => _config.OnboardPostHistory;

        public void Apply(ImportedHistoryProvisioning provisioning)
        {
            if (provisioning?.WhenOnboarding is { } whenOnboarding)
            {
                _config.OnboardPostHistory = whenOnboarding;
            }
        }
    }
}
