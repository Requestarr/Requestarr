using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Core.Backup;
using NzbDrone.Core.Caching;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.Housekeeping;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Update.Commands;

namespace NzbDrone.Core.Jobs
{
    public interface ITaskManager
    {
        IList<ScheduledTask> GetPending();
        List<ScheduledTask> GetAll();
        DateTime GetNextExecution(Type type);
    }

    public class TaskManager : ITaskManager, IHandle<ApplicationStartedEvent>, IHandle<CommandExecutedEvent>, IHandleAsync<ConfigSavedEvent>
    {
        private static readonly string LibraryCheck = typeof(Requestarr.Core.MediaServers.LibraryRepairCommand).FullName;
        private static readonly TimeSpan LibraryCheckFirstAfter = TimeSpan.FromMinutes(5);

        private readonly IScheduledTaskRepository _scheduledTaskRepository;
        private readonly IConfigService _configService;
        private readonly Logger _logger;
        private readonly ICached<ScheduledTask> _cache;

        public TaskManager(IScheduledTaskRepository scheduledTaskRepository, IConfigService configService, ICacheManager cacheManager, Logger logger)
        {
            _scheduledTaskRepository = scheduledTaskRepository;
            _configService = configService;
            _cache = cacheManager.GetCache<ScheduledTask>(GetType());
            _logger = logger;
        }

        public IList<ScheduledTask> GetPending()
        {
            return _cache.Values
                         .Where(c => c.Interval > 0 && c.LastExecution.AddMinutes(c.Interval) < DateTime.UtcNow)
                         .ToList();
        }

        public List<ScheduledTask> GetAll()
        {
            return _cache.Values.ToList();
        }

        public DateTime GetNextExecution(Type type)
        {
            var scheduledTask = _cache.Find(type.FullName);

            return scheduledTask.LastExecution.AddMinutes(scheduledTask.Interval);
        }

        public void Handle(ApplicationStartedEvent message)
        {
            var defaultTasks = new List<ScheduledTask>
                {
                    new ScheduledTask
                    {
                        Interval = 5,
                        TypeName = typeof(MessagingCleanupCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 5,
                        TypeName = typeof(ClearExpiredCacheCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 6 * 60,
                        TypeName = typeof(ApplicationUpdateCheckCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 6 * 60,
                        TypeName = typeof(CheckHealthCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 24 * 60,
                        TypeName = typeof(HousekeepingCommand).FullName
                    },

                    // Requestarr: is each Sonarr / Radarr reachable (outage alerts)?
                    new ScheduledTask
                    {
                        Interval = 1,
                        TypeName = typeof(Requestarr.Core.Backends.ConnectionCheckCommand).FullName
                    },

                    // Requestarr: the backup availability poll (the service decides when it's due).
                    new ScheduledTask
                    {
                        Interval = 5,
                        TypeName = typeof(Requestarr.Core.Availability.AvailabilityCheckCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 1,
                        TypeName = typeof(Requestarr.Core.Removals.RemovalCheckCommand).FullName
                    },

                    // Requestarr: cards members left open, and the updates that waited for them.
                    new ScheduledTask
                    {
                        Interval = 1,
                        TypeName = typeof(Requestarr.Core.Discord.Waiting.OpenCardCheckCommand).FullName
                    },

                    // Requestarr: how each /replace's replacement is getting on.
                    new ScheduledTask
                    {
                        Interval = 1,
                        TypeName = typeof(Requestarr.Core.BadEpisodes.EpisodeFlagCheckCommand).FullName
                    },

                    // Requestarr: titles being put right on the media server.
                    new ScheduledTask
                    {
                        Interval = 1,
                        TypeName = typeof(Requestarr.Core.MediaServers.MediaServerFixCheckCommand).FullName
                    },

                    // Requestarr: what the media server shows, next to what the apps have.
                    new ScheduledTask
                    {
                        Interval = 24 * 60,
                        TypeName = LibraryCheck
                    },

                    // Requestarr: is a newer version out?
                    new ScheduledTask
                    {
                        Interval = 24 * 60,
                        TypeName = typeof(Requestarr.Core.Announcements.NewVersionCheckCommand).FullName
                    },

                    // Requestarr: every connection's titles, for the lists /replace, /upgrade and /subtitles pick from.
                    new ScheduledTask
                    {
                        Interval = 15,
                        TypeName = typeof(Requestarr.Core.Library.LibraryTitlesRefreshCommand).FullName
                    },

                    // Requestarr: whether each running /upgrade's better copy has come.
                    new ScheduledTask
                    {
                        Interval = 5,
                        TypeName = typeof(Requestarr.Core.Upgrades.TitleUpgradeCheckCommand).FullName
                    },

                    // Requestarr: titles a search for versions couldn't take out of Sonarr or Radarr again.
                    new ScheduledTask
                    {
                        Interval = 15,
                        TypeName = typeof(Requestarr.Core.Editions.VersionSearchTidyCommand).FullName
                    },

                    // Requestarr: media server shares whose last update failed, tried again.
                    new ScheduledTask
                    {
                        Interval = 15,
                        TypeName = typeof(Requestarr.Core.MediaServers.MediaServerShareCheckCommand).FullName
                    },

                    // Requestarr: media server invites members accepted; the server is asked only while one waits.
                    new ScheduledTask
                    {
                        Interval = 2,
                        TypeName = typeof(Requestarr.Core.MediaServers.MediaServerInviteCheckCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = GetBackupInterval(),
                        TypeName = typeof(BackupCommand).FullName
                    }
                };

            var currentTasks = _scheduledTaskRepository.All().ToList();

            _logger.Trace("Initializing jobs. Available: {0} Existing: {1}", defaultTasks.Count, currentTasks.Count);

            foreach (var job in currentTasks)
            {
                if (!defaultTasks.Any(c => c.TypeName == job.TypeName))
                {
                    _logger.Trace("Removing job from database '{0}'", job.TypeName);
                    _scheduledTaskRepository.Delete(job.Id);
                }
            }

            foreach (var defaultTask in defaultTasks)
            {
                var currentDefinition = currentTasks.SingleOrDefault(c => c.TypeName == defaultTask.TypeName) ?? defaultTask;

                currentDefinition.Interval = defaultTask.Interval;

                if (currentDefinition.Id == 0)
                {
                    currentDefinition.LastExecution = DateTime.UtcNow;

                    // Requestarr: what's wrong already is found soon after the update that brings the check, not a day later.
                    if (currentDefinition.TypeName == LibraryCheck)
                    {
                        currentDefinition.LastExecution = DateTime.UtcNow + LibraryCheckFirstAfter - TimeSpan.FromMinutes(currentDefinition.Interval);
                    }
                }

                currentDefinition.Priority = defaultTask.Priority;

                _cache.Set(currentDefinition.TypeName, currentDefinition);
                _scheduledTaskRepository.Upsert(currentDefinition);
            }
        }

        private int GetBackupInterval()
        {
            var intervalMinutes = _configService.BackupInterval;

            if (intervalMinutes < 1)
            {
                intervalMinutes = 1;
            }

            if (intervalMinutes > 7)
            {
                intervalMinutes = 7;
            }

            return intervalMinutes * 60 * 24;
        }

        public void Handle(CommandExecutedEvent message)
        {
            var scheduledTask = _scheduledTaskRepository.All().SingleOrDefault(c => c.TypeName == message.Command.Body.GetType().FullName);

            if (scheduledTask != null && message.Command.Body.UpdateScheduledTask)
            {
                _logger.Trace("Updating last run time for: {0}", scheduledTask.TypeName);

                var lastExecution = DateTime.UtcNow;
                var startTime = message.Command.StartedAt.Value;

                _scheduledTaskRepository.SetLastExecutionTime(scheduledTask.Id, lastExecution, startTime);

                var cached = _cache.Find(scheduledTask.TypeName);

                cached.LastExecution = lastExecution;
                cached.LastStartTime = startTime;
            }
        }

        public void HandleAsync(ConfigSavedEvent message)
        {
            var backup = _scheduledTaskRepository.GetDefinition(typeof(BackupCommand));
            backup.Interval = GetBackupInterval();

            _scheduledTaskRepository.UpdateMany(new List<ScheduledTask> { backup });

            _cache.Find(backup.TypeName).Interval = backup.Interval;
        }
    }
}
