namespace DoableStack.Infrastructure.Tests;

public class DeviceIdentityTests
{
    private static DeviceIdentity Resolve(string? name, string? hardware, string? thisHardware) =>
        DeviceIdentity.Resolve(name, hardware, thisHardware, () => "new-name");

    [Fact]
    public void A_first_start_makes_a_name() => Assert.Equal(new DeviceIdentity("new-name", "A"), Resolve(null, null, "A"));

    [Fact]
    public void The_same_computer_keeps_its_name() => Assert.Equal(new DeviceIdentity("mac", "A"), Resolve("mac", "A", "A"));

    [Fact]
    public void A_computer_set_up_from_anothers_backup_gets_a_name_of_its_own() =>
        Assert.Equal(new DeviceIdentity("new-name", "B"), Resolve("mac", "A", "B"));

    [Fact]
    public void A_name_from_before_the_hardware_was_remembered_is_kept() =>
        Assert.Equal(new DeviceIdentity("mac", "A"), Resolve("mac", null, "A"));

    // Otherwise a computer that does not tell would be a new device at every start.
    [Theory]
    [InlineData("A")]
    [InlineData(null)]
    public void A_name_is_kept_when_the_hardware_cannot_be_read(string? remembered) =>
        Assert.Equal(new DeviceIdentity("mac", remembered), Resolve("mac", remembered, null));
}
