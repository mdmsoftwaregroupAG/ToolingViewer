// This test runs only on Windows (WPF dependency); guarded with #if.
#if NET9_0_OR_GREATER && WINDOWS
using MdmTooling.Viewer.ViewModels;
using Xunit;

namespace MdmTooling.Tests;

public class MainVmConstructorTest
{
    [Fact]
    public void MainVm_Constructor_DoesNotThrow()
    {
        var vm = new MainVm();
        Assert.NotNull(vm.List);
        Assert.NotNull(vm.Detail);
        Assert.NotNull(vm.Mapping);
    }
}
#endif
