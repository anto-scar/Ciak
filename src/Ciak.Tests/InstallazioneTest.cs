using Ciak.Core;

namespace Ciak.Tests;

public class InstallazioneTest
{
    [Fact]
    public void App_installata()
    {
        using var c = new Cartella();
        Assert.False(AppInfo.IsInstalled(c.Path));
        File.WriteAllText(Path.Combine(c.Path, "unins000.exe"), "");
        Directory.CreateDirectory(Path.Combine(c.Path, "engine"));
        File.WriteAllText(Path.Combine(c.Path, "engine", "sd-server.exe"), "");
        Assert.True(AppInfo.IsInstalled(c.Path));
        Assert.Equal(new DirectoryInfo(c.Path).FullName.TrimEnd('\\'), AppInfo.FindRoot(c.Path).TrimEnd('\\'));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Ciak"), AppInfo.VideoDirFor(c.Path, true));
        Assert.Equal(Path.Combine(c.Path, "video"), AppInfo.VideoDirFor(c.Path, false));
    }
}
