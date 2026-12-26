using System.Diagnostics;
using System.Text;

namespace CodexUsageMonitor.Core.Services;

public sealed class SystemAppServerProcessFactory : IAppServerProcessFactory
{
    internal static ProcessStartInfo CreateStartInfo(string executable)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("app-server");
        startInfo.ArgumentList.Add("--stdio");
        return startInfo;
    }

    public IAppServerProcess Start(string executable)
    {
        var process = new Process { StartInfo = CreateStartInfo(executable) };
        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException("无法启动 Codex app-server");
        }

        return new SystemAppServerProcess(process);
    }

    private sealed class SystemAppServerProcess(Process process) : IAppServerProcess
    {
        public TextWriter StandardInput => process.StandardInput;
        public TextReader StandardOutput => process.StandardOutput;
        public TextReader StandardError => process.StandardError;
        public bool HasExited => process.HasExited;
        public void Kill() => process.Kill(entireProcessTree: true);
        public Task WaitForExitAsync(CancellationToken cancellationToken) => process.WaitForExitAsync(cancellationToken);
        public void Dispose() => process.Dispose();
    }
}
