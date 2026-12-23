using System.Diagnostics;

namespace LivingWorld.Tests.Integration.Multiverse.Incursions;

/// <summary>O hospedeiro do multiverso noutro processo: a própria DLL de testes, chamada como programa. O serviço mora na API, que os Workers não veem.</summary>
public static class HostProcess
{
    public static int Main(string[] args)
    {
        if (args is not ["incursion-hash", var seed, var act]) return 2;
        Console.WriteLine(IncursionHostTests.Digest(ulong.Parse(seed), act));
        return 0;
    }

    internal static string Run(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("dotnet", $"\"{typeof(HostProcess).Assembly.Location}\" {arguments}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        var error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"processo saiu com {process.ExitCode}: {error.Result}");
        return output.Trim();
    }
}
