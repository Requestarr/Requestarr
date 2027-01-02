using System;
using System.Collections.Generic;
using System.Linq;
using Dapper;
using NzbDrone.Common.Reflection;
using NzbDrone.Core.Authentication;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFilters;
using NzbDrone.Core.Datastore.Converters;
using NzbDrone.Core.Instrumentation;
using NzbDrone.Core.Jobs;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Tags;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Update.History;
using Requestarr.Core.Audit;
using Requestarr.Core.Backends;
using Requestarr.Core.Discord;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;
using static Dapper.SqlMapper;

namespace NzbDrone.Core.Datastore
{
    public static class TableMapping
    {
        static TableMapping()
        {
            Mapper = new TableMapper();
        }

        public static TableMapper Mapper { get; private set; }

        public static void Map()
        {
            RegisterMappers();

            Mapper.Entity<Config>("Config").RegisterModel();

            Mapper.Entity<ScheduledTask>("ScheduledTasks").RegisterModel()
                  .Ignore(i => i.Priority);

            Mapper.Entity<Log>("Logs").RegisterModel();

            Mapper.Entity<Tag>("Tags").RegisterModel();

            Mapper.Entity<User>("Users").RegisterModel();
            Mapper.Entity<CommandModel>("Commands").RegisterModel()
                  .Ignore(c => c.Message);

            Mapper.Entity<CustomFilter>("CustomFilters").RegisterModel();
            Mapper.Entity<UpdateHistory>("UpdateHistory").RegisterModel();

            // Requestarr
            Mapper.Entity<RequestarrUser>("RequestarrUsers").RegisterModel();
            Mapper.Entity<UserIdentity>("UserIdentities").RegisterModel();
            Mapper.Entity<UserMediaAccess>("UserMediaAccess").RegisterModel();
            Mapper.Entity<MediaServerAccount>("MediaServerAccounts").RegisterModel();
            Mapper.Entity<MediaServerAccessRequest>("MediaServerAccessRequests").RegisterModel();
            Mapper.Entity<PendingMatch>("MatchChecks").RegisterModel();
            Mapper.Entity<LookBack>("RepairLookBacks").RegisterModel();
            Mapper.Entity<MediaServerFix>("MediaServerFixes").RegisterModel()
                  .Ignore(f => f.IsOpen)
                  .Ignore(f => f.IsUnasked)
                  .Ignore(f => f.Order);
            Mapper.Entity<MediaServerProblem>("MediaServerProblems").RegisterModel()
                  .Ignore(p => p.IsWaiting)
                  .Ignore(p => p.Key);
            Mapper.Entity<Requestarr.Core.Library.SavedLibrary>("SavedLibraries").RegisterModel();
            Mapper.Entity<Requestarr.Core.Lookalikes.TitleWatch>("TitleWatches").RegisterModel();
            Mapper.Entity<MediaServerDefinition>("MediaServers").RegisterModel()
                  .Ignore(x => x.ImplementationName)
                  .Ignore(x => x.Message);
            Mapper.Entity<Requestarr.Core.Subtitles.SubtitleAppDefinition>("SubtitleApps").RegisterModel()
                  .Ignore(x => x.ImplementationName)
                  .Ignore(x => x.Message);
            Mapper.Entity<AuditEntry>("AuditEntries").RegisterModel();
            Mapper.Entity<DiscordGuildConfig>("DiscordGuildConfigs").RegisterModel();
            Mapper.Entity<BackendInstance>("Backends").RegisterModel()
                  .Ignore(x => x.ImplementationName)
                  .Ignore(x => x.Message);
            Mapper.Entity<Request>("Requests").RegisterModel();
            Mapper.Entity<Requestarr.Core.Music.MusicKey>("MusicKeys").RegisterModel();
            Mapper.Entity<RequestSubscriber>("RequestSubscribers").RegisterModel();
            Mapper.Entity<RemovalProposal>("RemovalProposals").RegisterModel();
            Mapper.Entity<RemovalFlag>("RemovalFlags").RegisterModel();
            Mapper.Entity<RemovalPrompt>("RemovalPrompts").RegisterModel();
            Mapper.Entity<Requestarr.Core.Access.AccessRequest>("AccessRequests").RegisterModel();
            Mapper.Entity<Requestarr.Core.Access.WelcomeGuard>("WelcomeGuards").RegisterModel();
            Mapper.Entity<Outage>("Outages").RegisterModel();
            Mapper.Entity<Requestarr.Core.Qa.QaChecklistItem>("QaChecklistItems").RegisterModel();
            Mapper.Entity<Requestarr.Core.Qa.BugReport>("BugReports").RegisterModel();
            Mapper.Entity<Requestarr.Core.Qa.BugReportGuard>("BugReportGuards").RegisterModel();
            Mapper.Entity<Requestarr.Core.Imports.ImportedMessage>("ImportedMessages").RegisterModel();
            Mapper.Entity<Requestarr.Core.Imports.HistoryPost>("HistoryPosts").RegisterModel();
            Mapper.Entity<Requestarr.Core.SeriesFixes.SeriesFix>("SeriesFixes").RegisterModel();
            Mapper.Entity<Requestarr.Core.BadEpisodes.EpisodeFlag>("EpisodeFlags").RegisterModel();
            Mapper.Entity<Requestarr.Core.Anime.LanguageSwitch>("LanguageSwitches").RegisterModel();
            Mapper.Entity<Requestarr.Core.Music.QualitySwitch>("QualitySwitches").RegisterModel();
            Mapper.Entity<Requestarr.Core.Upgrades.UpgradeAsk>("UpgradeAsks").RegisterModel();
            Mapper.Entity<Requestarr.Core.Upgrades.TitleUpgrade>("TitleUpgrades").RegisterModel();
            Mapper.Entity<Requestarr.Core.Upgrades.UpgradeProfile>("UpgradeProfiles").RegisterModel();
            Mapper.Entity<Requestarr.Core.Admin.AdminFeedCard>("AdminFeedCards").RegisterModel();
            Mapper.Entity<RepairAnswer>("RepairAnswers").RegisterModel();
            Mapper.Entity<Requestarr.Core.Discord.Waiting.OpenCard>("OpenCards").RegisterModel();
            Mapper.Entity<Requestarr.Core.Discord.Waiting.HeldUpdate>("HeldUpdates").RegisterModel();
            Mapper.Entity<Requestarr.Core.TitleSettings.TitleSetting>("TitleSettings").RegisterModel()
                .Ignore(s => s.IsEmpty);
        }

        private static void RegisterMappers()
        {
            RegisterEmbeddedConverter();
            RegisterProviderSettingConverter();

            SqlMapper.RemoveTypeMap(typeof(DateTime));
            SqlMapper.AddTypeHandler(new DapperUtcConverter());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<Dictionary<string, string>>());
            SqlMapper.AddTypeHandler(new CookieConverter());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<List<int>>());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<List<KeyValuePair<string, int>>>());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<KeyValuePair<string, int>>());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<List<string>>());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<List<Requestarr.Core.Users.ContentType>>());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<List<ClearedEntry>>());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<Repair>());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<List<RepairAsker>>());
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<HashSet<int>>());
            SqlMapper.AddTypeHandler(new OsPathConverter());
            SqlMapper.RemoveTypeMap(typeof(Guid));
            SqlMapper.RemoveTypeMap(typeof(Guid?));
            SqlMapper.AddTypeHandler(new GuidConverter());
            SqlMapper.RemoveTypeMap(typeof(TimeSpan));
            SqlMapper.RemoveTypeMap(typeof(TimeSpan?));
            SqlMapper.AddTypeHandler(new TimeSpanConverter());
            SqlMapper.AddTypeHandler(new CommandConverter());
            SqlMapper.AddTypeHandler(new SystemVersionConverter());
        }

        private static void RegisterProviderSettingConverter()
        {
            var settingTypes = typeof(IProviderConfig).Assembly.ImplementationsOf<IProviderConfig>()
                .Where(x => !x.ContainsGenericParameters);

            var providerSettingConverter = new ProviderSettingConverter();
            foreach (var embeddedType in settingTypes)
            {
                SqlMapper.AddTypeHandler(embeddedType, providerSettingConverter);
            }
        }

        private static void RegisterEmbeddedConverter()
        {
            var embeddedTypes = typeof(IEmbeddedDocument).Assembly.ImplementationsOf<IEmbeddedDocument>();

            var embeddedConverterDefinition = typeof(EmbeddedDocumentConverter<>).GetGenericTypeDefinition();
            var genericListDefinition = typeof(List<>).GetGenericTypeDefinition();

            foreach (var embeddedType in embeddedTypes)
            {
                var embeddedListType = genericListDefinition.MakeGenericType(embeddedType);

                RegisterEmbeddedConverter(embeddedType, embeddedConverterDefinition);
                RegisterEmbeddedConverter(embeddedListType, embeddedConverterDefinition);
            }
        }

        private static void RegisterEmbeddedConverter(Type embeddedType, Type embeddedConverterDefinition)
        {
            var embeddedConverterType = embeddedConverterDefinition.MakeGenericType(embeddedType);
            var converter = (ITypeHandler)Activator.CreateInstance(embeddedConverterType);

            SqlMapper.AddTypeHandler(embeddedType, converter);
        }
    }
}
