using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;

namespace ScreenPilot.Core.Tests;

public class IdentificationTests
{
    [Theory]
    [InlineData("HDMI1", 0x11)]
    [InlineData("hdmi2", 0x12)]
    [InlineData("DP1", 0x0F)]
    [InlineData("0x11", 0x11)]
    [InlineData("0X0f", 0x0F)]
    [InlineData("11", 0x11)]
    [InlineData("0F", 0x0F)]
    [InlineData("90", 0x90)]
    public void Input_source_parses_names_and_hex(string text, byte expected)
    {
        Assert.True(InputSources.TryParse(text, out var code));
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData("HDMI9")]
    [InlineData("0x123")]
    [InlineData("")]
    [InlineData("zz")]
    public void Input_source_rejects_garbage(string text)
    {
        Assert.False(InputSources.TryParse(text, out _));
    }

    [Fact]
    public void Input_display_shows_hex_next_to_name()
    {
        Assert.Equal("HDMI1 (11)", InputSources.Display(0x11));
        Assert.Equal("0x13", InputSources.Display(0x13));
    }

    [Fact]
    public void Real_device_path_matches_wmi_instance_name()
    {
        var edid = new[]
        {
            new EdidInfo("VSC", "E635", "V9W000000001", "VX3276-QHD", @"DISPLAY\VSCE635\5&76d24a5&2&UID4358_0"),
            new EdidInfo("AUS", "2760", "KBLMQS000001", "PA27A", @"DISPLAY\AUS2760\5&76d24a5&2&UID4353_0"),
        };
        var path = @"\\?\DISPLAY#AUS2760#5&76d24a5&2&UID4353#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";

        var match = EdidReader.Match(edid, path);

        Assert.NotNull(match);
        Assert.Equal("PA27A", match!.FriendlyName);
        Assert.Null(EdidReader.Match(edid, ""));
    }

    [Fact]
    public void Key_from_edid_uses_serial()
    {
        var key = MonitorKey.FromEdid(new EdidInfo("AUS", "2760", "KBLMQS000001", "PA27A", @"DISPLAY\AUS2760\5&76d24a5&2&UID4353_0"));

        Assert.Equal("AUS-2760-KBLMQS000001", key.ToString());
        Assert.False(key.IsFallback);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0000")]
    public void Key_without_serial_falls_back_to_instance_uid(string serial)
    {
        var key = MonitorKey.FromEdid(new EdidInfo("GSM", "5B7F", serial, null, @"DISPLAY\GSM5B7F\5&abc&0&UID4357_0"));

        Assert.Equal("GSM-5B7F-UID4357", key.ToString());
    }

    [Fact]
    public void Key_sanitizes_separators_and_round_trips()
    {
        var key = MonitorKey.FromEdid(new EdidInfo("DEL", "A0A4", "AB-12 34", null, @"DISPLAY\DELA0A4\1&2&UID1_0"));

        Assert.Equal("DEL-A0A4-AB_12_34", key.ToString());
        Assert.True(MonitorKey.TryParse(key.ToString(), out var parsed));
        Assert.Equal(key, parsed);
    }

    [Fact]
    public void Fallback_key_uses_model_and_index()
    {
        var key = MonitorKey.Fallback("PA27A", 2);

        Assert.Equal("CAPS-PA27A-2", key.ToString());
        Assert.True(key.IsFallback);
    }
}
