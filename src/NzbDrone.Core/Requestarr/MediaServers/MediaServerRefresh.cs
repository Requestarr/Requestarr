using System;
using System.Linq;
using NLog;

namespace Requestarr.Core.MediaServers
{
    // Has every connected media server look at a title's files again, for something new beside the video (subtitles).
    public interface IMediaServerRefresh
    {
        // Never fails: a server that can't be asked finds the files on its own next scan.
        void Refresh(MediaServerTitle title);
    }

    public class MediaServerRefresh : IMediaServerRefresh
    {
        private readonly IMediaServerFactory _factory;
        private readonly Logger _logger;

        public MediaServerRefresh(IMediaServerFactory factory, Logger logger)
        {
            _factory = factory;
            _logger = logger;
        }

        public void Refresh(MediaServerTitle title)
        {
            foreach (var definition in _factory.All().Where(d => d.Enable))
            {
                try
                {
                    var found = _factory.GetInstance(definition).Refresh(title);
                    _logger.Debug("{0} {1} '{2}'", definition.Name, found ? "is looking again at" : "doesn't have", title.Title);
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Could not have {0} look again at '{1}'", definition.Name, title.Title);
                }
            }
        }
    }
}
