using Requestarr.Core.Admin;
using Requestarr.Core.Editions;
using Requestarr.Core.Library;
using Requestarr.Core.Lookalikes;
using Requestarr.Core.Requests;
using Requestarr.Test.Common.AutoMoq;

namespace Requestarr.Core.Test.Discord.Harness
{
    // The request service with everything a request goes through on its way to an app. Every scenario and live check that
    // sends requests takes it from here: with a part left out, sending one fails. The admins' feed too, which every /repair, /replace and /upgrade posts to.
    public static class RequestServices
    {
        public static void UseRequestService(this AutoMoqer mocker)
        {
            mocker.SetConstant<IEditionService>(mocker.Resolve<EditionService>());
            mocker.SetConstant<IEditionSearch>(mocker.Resolve<EditionSearch>());
            mocker.UseLibraryTitles();
            mocker.SetConstant<ITitleWatchRepository>(mocker.Resolve<TitleWatchRepository>());
            mocker.SetConstant<ILookalikeService>(mocker.Resolve<LookalikeService>());
            mocker.SetConstant<IRequestService>(mocker.Resolve<RequestService>());
            mocker.SetConstant<IAdminFeedCardRepository>(mocker.Resolve<AdminFeedCardRepository>());
            mocker.SetConstant<IAdminFeed>(mocker.Resolve<AdminFeed>());
        }

        // A scenario with a clock of its own has set these already.
        private static void UseLibraryTitles(this AutoMoqer mocker)
        {
            if (mocker.Resolve<ILibraryTitles>() is LibraryTitles)
            {
                return;
            }

            mocker.SetConstant<ISavedLibraryRepository>(mocker.Resolve<SavedLibraryRepository>());
            mocker.SetConstant<ILibraryTitles>(mocker.Resolve<LibraryTitles>());
        }
    }
}
