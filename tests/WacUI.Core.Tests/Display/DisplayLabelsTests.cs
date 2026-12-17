using WacUI.Core.Display;

namespace WacUI.Core.Tests.Display;

public class DisplayLabelsTests
{
    [Fact]
    public void Make_KeepsDistinctNames() =>
        Assert.Equal(["DELL U2720Q", "LG ULTRAGEAR"], DisplayLabels.Make(["DELL U2720Q", "LG ULTRAGEAR"]));

    [Fact]
    public void Make_NumbersTwoMonitorsOfTheSameModel() =>
        Assert.Equal(["DELL P2419H (1)", "DELL P2419H (2)", "LG"], DisplayLabels.Make(["DELL P2419H", "DELL P2419H", "LG"]));

    [Fact]
    public void Make_NamesUnknownMonitorsByTheirPosition() =>
        Assert.Equal(["Écran 1", "Écran 2", "BenQ GW2480"], DisplayLabels.Make([null, "Generic PnP Monitor", " BenQ GW2480 "]));
}
