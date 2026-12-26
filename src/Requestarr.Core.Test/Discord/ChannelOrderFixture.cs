using FluentAssertions;
using NUnit.Framework;
using Requestarr.Core.Discord;

namespace Requestarr.Core.Test.Discord
{
    [TestFixture]
    public class ChannelOrderFixture
    {
        [Test]
        public void what_isnt_requestarrs_stays_where_it_is()
        {
            ChannelOrder.Arrange(new ulong[] { 1, 30, 2, 10, 3, 20 }, new ulong[] { 10, 20, 30 }).Should().Equal(1UL, 10UL, 2UL, 20UL, 3UL, 30UL);
        }

        [Test]
        public void one_that_isnt_there_is_left_out()
        {
            ChannelOrder.Arrange(new ulong[] { 20, 10 }, new ulong[] { 10, 15, 20 }).Should().Equal(10UL, 20UL);
        }
    }
}
