using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace Requestarr.Core.Discord.Waiting
{
    // An update to a member that waits, or waited, until nothing is open in their channel. Whoever sent it knows it by a
    // message ID made from its number (HeldUpdates.IdOf), which goes on meaning the message it became.
    public class HeldUpdate : ModelBase
    {
        public string ChannelId { get; set; }

        // When its latest news came: updates are posted in that order.
        public DateTime Held { get; set; }

        // The message as it stands now; null once posted.
        public string Message { get; set; }

        // The message it takes the place of, which goes when it's posted.
        public string Replaces { get; set; }

        // What it's about, when whoever sent it said so (InteractionReply.About).
        public string About { get; set; }

        // The real message, once posted.
        public string PostedAs { get; set; }
    }

    public interface IHeldUpdateRepository : IBasicRepository<HeldUpdate>
    {
        // Oldest news first.
        List<HeldUpdate> Waiting();
        List<HeldUpdate> Waiting(ulong channel);
    }

    public class HeldUpdateRepository : BasicRepository<HeldUpdate>, IHeldUpdateRepository
    {
        public HeldUpdateRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<HeldUpdate> Waiting() => Query(u => u.PostedAs == null).OrderBy(u => u.Held).ThenBy(u => u.Id).ToList();

        public List<HeldUpdate> Waiting(ulong channel)
        {
            var id = channel.ToString();
            return Query(u => u.PostedAs == null && u.ChannelId == id).OrderBy(u => u.Held).ThenBy(u => u.Id).ToList();
        }
    }

    // An update that waited is posted now. Message: the ID its sender knows it by. A time limit it carries starts now.
    public class HeldUpdatePostedEvent : IEvent
    {
        public string Message { get; init; }
        public DateTime Held { get; init; }
        public DateTime Posted { get; init; }
    }
}
