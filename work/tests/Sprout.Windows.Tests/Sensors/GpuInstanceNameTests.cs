using Sprout.Windows.Sensors;

namespace Sprout.Windows.Tests.Sensors;

public class GpuInstanceNameTests
{
    [Fact]
    public void Parses_pid_and_engine()
    {
        Assert.True(GpuUsageReader.TryParseInstance("pid_1234_luid_0x00000000_0x0000C0DE_phys_0_eng_3_engtype_3D", out var pid, out var engine));
        Assert.Equal(1234, pid);
        Assert.Equal("luid_0x00000000_0x0000C0DE_phys_0_eng_3_engtype_3D", engine.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("_Total")]
    [InlineData("pid_")]
    [InlineData("pid_abc_luid_0")]
    [InlineData("pid_42")]
    [InlineData("pid_42_")]
    public void Rejects_names_that_are_not_per_process_engines(string name)
    {
        Assert.False(GpuUsageReader.TryParseInstance(name, out _, out _));
    }
}
