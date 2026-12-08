using Pawtrace;

namespace Pawtrace.Tests;

public class InfoTests
{
    [Fact]
    public void The_library_has_a_name() => Assert.Equal("Pawtrace", PtInfo.Name);
}
