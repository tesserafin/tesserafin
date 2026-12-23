using System.Collections.Generic;
using System.Linq;
using Tesserafin.Server.Diagnostics.RemoteAccess;

namespace Tesserafin.Server.Integration.Tests;

/// <summary>Fixed listener observations. Binds nothing.</summary>
public sealed class FakeTcpListenerSource : ITcpListenerSource
{
    public IReadOnlyList<PortListenerObservation> Observe(IReadOnlyList<int> ports)
        => ports.Select(p => new PortListenerObservation(
            p,
            p == 443 ? ListenerObservationOutcome.ObservedListener : ListenerObservationOutcome.NoListenerObserved)).ToList();
}
