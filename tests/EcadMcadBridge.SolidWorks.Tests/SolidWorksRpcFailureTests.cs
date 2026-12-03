using System.Runtime.InteropServices;
using EcadMcadBridge.SolidWorks.Interop;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class SolidWorksRpcFailureTests
{
    [Theory]
    [InlineData(unchecked((int)0x800706BA))]
    [InlineData(unchecked((int)0x800706BE))]
    [InlineData(unchecked((int)0x80010108))]
    [InlineData(unchecked((int)0x80010007))]
    public void RpcAndDisconnectedErrors_AreUnavailable(int hresult)
    {
        Assert.True(SolidWorksComFailure.IsUnavailable(new COMException("lost", hresult)));
    }

    [Fact]
    public void OrdinaryComError_IsNotTreatedAsConnectionLoss()
    {
        Assert.False(SolidWorksComFailure.IsUnavailable(
            new COMException("ordinary", unchecked((int)0x80004005))));
    }
}
