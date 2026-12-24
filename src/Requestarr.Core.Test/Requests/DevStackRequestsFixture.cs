using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using Requestarr.Core.Removals;
using Requestarr.Core.Requests;
using Requestarr.Core.Test.Framework;
using Requestarr.Core.Users;

namespace Requestarr.Core.Test.Requests
{
    // The local test stacks' setup makes the test member's request for them: as theirs, every season, through the request
    // service. Anywhere else there is no such thing.
    [TestFixture]
    public class DevStackRequestsFixture : CoreTest<DevStackRequests>
    {
        private const ulong Member = 4242;
        private const int Pokemon = 76703;

        private RequestarrUser _user;

        [SetUp]
        public void Setup()
        {
            _user = new RequestarrUser { Id = 7, DisplayName = "member" };
            Mocker.GetMock<IUserManagementService>().Setup(s => s.FindByDiscordId(Member)).Returns(_user);
            Mocker.GetMock<IRequestService>()
                .Setup(s => s.RequestAsync(It.IsAny<RequestCaller>(), It.IsAny<ContentType>(), It.IsAny<int>(), It.IsAny<SeasonChoice>(), It.IsAny<string>()))
                .ReturnsAsync(new RequestResult(true, "sent", new Request { Id = 3 }, RequestOutcome.Sent));
        }

        private void OnTestStack(bool isTestStack) => Mocker.GetMock<IDevFastVotes>().SetupGet(v => v.DevStack).Returns(isTestStack);

        [Test]
        public async Task on_a_test_stack_the_request_is_the_members_own_for_every_season()
        {
            OnTestStack(true);

            var result = await Subject.RequestAsync(Member, ContentType.Tv, Pokemon);

            result.Request.Id.Should().Be(3);
            Mocker.GetMock<IRequestService>().Verify(s => s.RequestAsync(
                It.Is<RequestCaller>(c => c.User == _user && !c.AsAdmin && c.Actor.UserId == _user.Id && c.Actor.Description.StartsWith("discord:4242")),
                ContentType.Tv,
                Pokemon,
                It.Is<SeasonChoice>(s => s.All && s.Future)));
        }

        [Test]
        public async Task someone_who_isnt_a_member_is_refused()
        {
            OnTestStack(true);

            var result = await Subject.RequestAsync(Member + 1, ContentType.Tv, Pokemon);

            result.Success.Should().BeFalse();
            Mocker.GetMock<IRequestService>().Verify(s => s.RequestAsync(It.IsAny<RequestCaller>(), It.IsAny<ContentType>(), It.IsAny<int>(), It.IsAny<SeasonChoice>(), It.IsAny<string>()), Times.Never());
        }

        [Test]
        public async Task anywhere_else_there_is_no_such_request()
        {
            OnTestStack(false);

            (await Subject.RequestAsync(Member, ContentType.Tv, Pokemon)).Should().BeNull();
            Mocker.GetMock<IRequestService>().Verify(s => s.RequestAsync(It.IsAny<RequestCaller>(), It.IsAny<ContentType>(), It.IsAny<int>(), It.IsAny<SeasonChoice>(), It.IsAny<string>()), Times.Never());
        }
    }
}
