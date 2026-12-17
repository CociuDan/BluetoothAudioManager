using BluetoothAudioManager.Core.Enums;
using BluetoothAudioManager.Core.Helpers;

namespace BluetoothAudioManager.Tests.Helpers;

public class JabraSoundModesTests
{
    [Theory]
    [InlineData("off", JabraSoundMode.Off)]
    [InlineData("anc", JabraSoundMode.Anc)]
    [InlineData("hearThrough", JabraSoundMode.HearThrough)]
    [InlineData("hearThroughMix", JabraSoundMode.HearThrough)]
    public void FromKit_KnowsTheKitsNames(string name, JabraSoundMode expected)
    {
        Assert.Equal(expected, JabraSoundModes.FromKit(name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("somethingNew")]
    public void FromKit_IsNullForUnknownNames(string? name)
    {
        Assert.Null(JabraSoundModes.FromKit(name));
    }

    [Theory]
    [InlineData(JabraSoundMode.Off)]
    [InlineData(JabraSoundMode.Anc)]
    [InlineData(JabraSoundMode.HearThrough)]
    public void ToKit_RoundTrips(JabraSoundMode mode)
    {
        Assert.Equal(mode, JabraSoundModes.FromKit(JabraSoundModes.ToKit(mode)));
    }
}
