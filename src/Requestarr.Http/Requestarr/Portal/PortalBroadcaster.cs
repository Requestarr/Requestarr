using System;
using NzbDrone.Common.TPL;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.SignalR;
using Requestarr.Core.Access;
using Requestarr.Core.Anime;
using Requestarr.Core.Backends;
using Requestarr.Core.Library;
using Requestarr.Core.MediaServers;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Users;

namespace Requestarr.Http.Portal
{
    // Tells the web app's open pages that the portal changed, wherever the change came from (Discord, the web app, a
    // download), as Servarr's controllers broadcast their resources (RestControllerWithSignalR): a "requests",
    // "members", "queue" or "library" message with the "sync" action, which Servarr's SignalRConnector turns into reading
    // them again, as Sonarr's pages do. A burst of changes (an import, a vote closing) sends one message after it settles.
    public class PortalBroadcaster : IHandle<ModelEvent<Request>>,
                                     IHandle<ModelEvent<RequestSubscriber>>,
                                     IHandle<ModelEvent<RemovalProposal>>,
                                     IHandle<ModelEvent<RequestarrUser>>,
                                     IHandle<ModelEvent<UserMediaAccess>>,
                                     IHandle<ModelEvent<AccessRequest>>,
                                     IHandle<ModelEvent<Outage>>,
                                     IHandle<ModelEvent<MediaServerProblem>>,
                                     IHandle<ModelEvent<LanguageSwitch>>,
                                     IHandle<ModelEvent<Requestarr.Core.Music.QualitySwitch>>,
                                     IHandle<ModelEvent<Requestarr.Core.Upgrades.UpgradeAsk>>,
                                     IHandle<MediaServerLinkedEvent>,
                                     IHandle<MediaServerUnlinkedEvent>,
                                     IHandle<AdminQueueChangedEvent>,
                                     IHandle<AppNewsEvent>,
                                     IHandle<LibraryChangedEvent>
    {
        // How long the portal must be quiet before the pages are told.
        private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1);

        private readonly IBroadcastSignalRMessage _signalR;
        private readonly Debouncer _requests;
        private readonly Debouncer _members;
        private readonly Debouncer _queue;
        private readonly Debouncer _library;

        public PortalBroadcaster(IBroadcastSignalRMessage signalR)
        {
            _signalR = signalR;
            _requests = new Debouncer(() => Send("requests"), Settle);
            _members = new Debouncer(() => Send("members"), Settle);
            _queue = new Debouncer(() => Send("queue"), Settle);
            _library = new Debouncer(() => Send("library"), Settle);
        }

        public void Handle(ModelEvent<Request> message) => RequestsChanged();

        public void Handle(ModelEvent<RequestSubscriber> message) => RequestsChanged();

        public void Handle(ModelEvent<RemovalProposal> message) => RequestsChanged();

        public void Handle(ModelEvent<RequestarrUser> message) => _members.Execute();

        public void Handle(ModelEvent<UserMediaAccess> message) => _members.Execute();

        // Members lists each member's account on the media server.
        public void Handle(MediaServerLinkedEvent message) => _members.Execute();

        public void Handle(MediaServerUnlinkedEvent message) => _members.Execute();

        public void Handle(ModelEvent<AccessRequest> message) => _queue.Execute();

        public void Handle(ModelEvent<Outage> message) => _queue.Execute();

        public void Handle(ModelEvent<MediaServerProblem> message) => _queue.Execute();

        // An ask to switch a show's language shows in the queue and on its request's page.
        public void Handle(ModelEvent<LanguageSwitch> message) => RequestsChanged();

        // So does an ask to lower an artist's quality.
        public void Handle(ModelEvent<Requestarr.Core.Music.QualitySwitch> message) => RequestsChanged();

        public void Handle(ModelEvent<Requestarr.Core.Upgrades.UpgradeAsk> message) => RequestsChanged();

        public void Handle(AdminQueueChangedEvent message) => _queue.Execute();

        public void Handle(AppNewsEvent message) => _library.Execute();

        public void Handle(LibraryChangedEvent message) => _library.Execute();

        // A request's change shows in Requests, in its requester's and followers' counts, and in the queue.
        private void RequestsChanged()
        {
            _requests.Execute();
            _members.Execute();
            _queue.Execute();
        }

        private void Send(string name)
        {
            if (_signalR.IsConnected)
            {
                _signalR.BroadcastMessage(new SignalRMessage { Name = name, Body = new { Action = "sync" } });
            }
        }
    }
}
