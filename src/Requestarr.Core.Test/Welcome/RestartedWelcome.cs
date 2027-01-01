using System;
using System.Linq;
using Requestarr.Core.Discord;
using Requestarr.Test.Common.AutoMoq;

namespace Requestarr.Core.Test.Welcome
{
    public static class RestartedWelcome
    {
        // The welcomes as a new start of Requestarr keeps them, remembering nothing of what the last one posted. The test's
        // own services are used, where Resolve would answer with the same MemberWelcome again.
        public static MemberWelcome NewWelcome(this AutoMoqer mocker)
        {
            var services = typeof(MemberWelcome).GetConstructors().Single().GetParameters()
                .Select(p => mocker.Container.Resolve(p.ParameterType, DryIoc.IfUnresolved.Throw))
                .ToArray();

            return (MemberWelcome)Activator.CreateInstance(typeof(MemberWelcome), services);
        }
    }
}
