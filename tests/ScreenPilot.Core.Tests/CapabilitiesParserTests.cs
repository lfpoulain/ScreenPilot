using ScreenPilot.Core.Ddc;

namespace ScreenPilot.Core.Tests;

public class CapabilitiesParserTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void Pa27a_real_string_lists_five_inputs_and_core_codes()
    {
        var caps = CapabilitiesParser.Parse(Fixture("pa27a.caps.txt"));

        Assert.Equal("PA27A", caps.Model);
        Assert.Equal("LCD", caps.Type);
        Assert.Equal("2.2", caps.MccsVersion);
        Assert.Equal(new byte[] { 0x0F, 0x10, 0x11, 0x12, 0x13 }, caps.InputSources);
        Assert.True(caps.Supports(VcpCodes.Brightness));
        Assert.True(caps.Supports(VcpCodes.Contrast));
        Assert.True(caps.Supports(VcpCodes.Volume));
        Assert.Equal(new byte[] { 0x01, 0x05 }, caps.Vcp[VcpCodes.PowerMode]);
        Assert.Empty(caps.Vcp[VcpCodes.Brightness]);
        Assert.Equal(21, caps.Vcp[0xCC].Count);
    }

    [Fact]
    public void Vx3276_real_string_with_lowercase_hex_and_double_spaces()
    {
        var caps = CapabilitiesParser.Parse(Fixture("vx3276-qhd.caps.txt"));

        Assert.Equal("RTK", caps.Model);
        Assert.Equal(new byte[] { 0x0F, 0x10, 0x11, 0x12 }, caps.InputSources);
        Assert.Contains((byte)0x0A, caps.Vcp[0xCC]);
        Assert.Contains((byte)0x0C, caps.Vcp[0xCC]);
        Assert.True(caps.Supports(0xFF));
    }

    [Fact]
    public void Codes_without_spaces_are_split_in_pairs()
    {
        var caps = CapabilitiesParser.Parse("(model(X)vcp(1012 60(0F1011)D6(0104)))");

        Assert.True(caps.Supports(0x10));
        Assert.True(caps.Supports(0x12));
        Assert.Equal(new byte[] { 0x0F, 0x10, 0x11 }, caps.InputSources);
        Assert.Equal(new byte[] { 0x01, 0x04 }, caps.Vcp[0xD6]);
    }

    [Fact]
    public void Truncated_string_keeps_what_was_read()
    {
        var caps = CapabilitiesParser.Parse("(prot(monitor)model(Trunc)vcp(10 12 60(0F 11");

        Assert.Equal("Trunc", caps.Model);
        Assert.True(caps.Supports(0x10));
        Assert.Equal(new byte[] { 0x0F, 0x11 }, caps.InputSources);
    }

    [Fact]
    public void Nested_groups_in_values_are_ignored()
    {
        var caps = CapabilitiesParser.Parse("(vcp(60(0F (AA BB) 11) 10))");

        Assert.Equal(new byte[] { 0x0F, 0x11 }, caps.InputSources);
        Assert.True(caps.Supports(0x10));
    }

    [Fact]
    public void Missing_outer_parens_and_trailing_nulls_are_tolerated()
    {
        var caps = CapabilitiesParser.Parse("model(Y)vcp(10 60(01 03))\0\0");

        Assert.Equal("Y", caps.Model);
        Assert.Equal(new byte[] { 0x01, 0x03 }, caps.InputSources);
        Assert.DoesNotContain('\0', caps.Raw);
    }

    [Fact]
    public void Garbage_gives_empty_capabilities()
    {
        var caps = CapabilitiesParser.Parse("???");

        Assert.Null(caps.Model);
        Assert.Empty(caps.Vcp);
        Assert.Empty(caps.InputSources);
    }

    [Fact]
    public void Repeated_vcp_key_is_merged()
    {
        var caps = CapabilitiesParser.Parse("(vcp(10 12)vcp(60(11 12)))");

        Assert.True(caps.Supports(0x10));
        Assert.Equal(new byte[] { 0x11, 0x12 }, caps.InputSources);
    }
}
