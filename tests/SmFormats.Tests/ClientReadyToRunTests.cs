using System;
using System.Diagnostics;
using System.IO;
using Xunit;

namespace SmFormats.Tests;

/// <summary>
/// perf-1221 P2: the exported client is compiled ahead of time (ReadyToRun). Godot's export runs <c>dotnet publish -r &lt;rid&gt; -c ExportRelease</c> on
/// <c>client/SmClient.csproj</c>; these tests ask MSBuild what that project evaluates <c>PublishReadyToRun</c> to, with and without a runtime identifier
/// and with the <c>SmReadyToRun=false</c> switch the server already has (spec "Client ReadyToRun").
/// </summary>
public sealed class ClientReadyToRunTests
{
    [Fact]
    [Trait("Speed", "Slow")]
    public void An_export_publish_of_the_client_is_ReadyToRun()
    {
        Assert.Equal("true", Property("client/SmClient.csproj", "PublishReadyToRun", "-p:RuntimeIdentifier=win-x64", "-p:Configuration=ExportRelease", "-p:GodotTargetPlatform=windows"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_plain_build_and_the_switch_stay_JIT_only()
    {
        Assert.Equal("", Property("client/SmClient.csproj", "PublishReadyToRun", "-p:Configuration=Debug"));
        Assert.Equal("", Property("client/SmClient.csproj", "PublishReadyToRun", "-p:RuntimeIdentifier=win-x64", "-p:Configuration=ExportRelease", "-p:SmReadyToRun=false"));
        // The same switch turns the server's off too, so one property gives a JIT-only release.
        Assert.Equal("", Property("src/SmServer/SmServer.csproj", "PublishReadyToRun", "-p:RuntimeIdentifier=win-x64", "-p:SmReadyToRun=false"));
        Assert.Equal("true", Property("src/SmServer/SmServer.csproj", "PublishReadyToRun", "-p:RuntimeIdentifier=win-x64"));
    }

    static string Property(string project, string name, params string[] properties)
    {
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add("msbuild");
        info.ArgumentList.Add(Path.Combine(RepoRoot(), project));
        info.ArgumentList.Add("-nologo");
        info.ArgumentList.Add($"-getProperty:{name}");
        foreach (var p in properties) info.ArgumentList.Add(p);
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        string text = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(120_000), "dotnet msbuild did not finish in 120 s");
        Assert.True(process.ExitCode == 0, $"dotnet msbuild exit {process.ExitCode}: {text} {error.Result}");
        return text.Trim();
    }

    static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "SmReimpl.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("SmReimpl.slnx not found above the test's folder");
    }
}
