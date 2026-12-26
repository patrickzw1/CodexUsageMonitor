using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;

namespace CodexUsageMonitor.Core.Services;

public sealed class CodexExecutableLocator : ICodexExecutableLocator
{
    private const string OverrideVariable = "CODEX_USAGE_MONITOR_CODEX_PATH";
    private readonly Func<string, bool> _publisherVerifier;
    private readonly string _userProfile;
    private readonly string _programFiles;
    private readonly Func<IEnumerable<string>>? _desktopPackages;

    public CodexExecutableLocator()
        : this(
            VerifyOpenAiPublisher,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            RegisteredDesktopPackages)
    {
    }

    internal CodexExecutableLocator(
        Func<string, bool> publisherVerifier,
        string userProfile,
        string programFiles,
        Func<IEnumerable<string>>? desktopPackages = null)
    {
        _publisherVerifier = publisherVerifier;
        _userProfile = userProfile;
        _programFiles = programFiles;
        _desktopPackages = desktopPackages;
    }

    public string? LocateForThreadNames() => Locate(preferDesktop: true);

    public string? Locate() => Locate(preferDesktop: false);

    private string? Locate(bool preferDesktop)
    {
        var overridePath = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            var normalized = NormalizeAbsoluteLocalPath(overridePath);
            return normalized is not null && IsTrustedExecutable(normalized) ? normalized : null;
        }

        var candidates = EnumerateTrustedCandidates(preferDesktop);
        if (preferDesktop && _desktopPackages is not null)
        {
            candidates = _desktopPackages().Select(path => Path.Combine(path, "app", "resources", "codex.exe"))
                .Concat(candidates);
        }
        foreach (var candidate in candidates)
        {
            var normalized = NormalizeAbsoluteLocalPath(candidate);
            if (normalized is not null && IsTrustedExecutable(normalized))
            {
                return normalized;
            }
        }

        return null;
    }

    internal static string? NormalizeAbsoluteLocalPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return null;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            return new Uri(fullPath).IsUnc ? null : fullPath;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException)
        {
            return null;
        }
    }

    private bool IsTrustedExecutable(string path)
        => File.Exists(path) && _publisherVerifier(path);

    // A standard user can resolve their installed package even when WindowsApps cannot be enumerated.
    private static IEnumerable<string> RegisteredDesktopPackages()
    {
        const string family = "OpenAI.Codex_2p2nqsd0c76g0";
        const int insufficientBuffer = 122;
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 3)) yield break;
        uint count = 0, length = 0;
        if (GetPackagesByPackageFamily(family, ref count, null, ref length, IntPtr.Zero) != insufficientBuffer ||
            count is 0 or > 128 || length is 0 or > 32768) yield break;

        var names = new IntPtr[count];
        var buffer = Marshal.AllocHGlobal((int)length * sizeof(char));
        try
        {
            if (GetPackagesByPackageFamily(family, ref count, names, ref length, buffer) != 0) yield break;
            // The package name pointers refer to buffer and are valid only while we own it.
            for (var i = 0; i < count; i++)
            {
                uint size = 0;
                if (GetPackagePathByFullName(names[i], ref size, null) != insufficientBuffer ||
                    size is < 2 or > 32768) continue;
                var path = new char[size];
                if (GetPackagePathByFullName(names[i], ref size, path) == 0)
                    yield return new string(path, 0, (int)size - 1);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagesByPackageFamily(
        string family, ref uint count, [Out] IntPtr[]? names, ref uint length, IntPtr buffer);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagePathByFullName(IntPtr name, ref uint length, [Out] char[]? path);

    private IEnumerable<string> EnumerateTrustedCandidates(bool preferPlugin)
    {
        var sandbox = Path.Combine(_userProfile, ".codex", ".sandbox-bin", "codex.exe");
        var plugin = Path.Combine(_userProfile, ".codex", "plugins", ".plugin-appserver", "codex.exe");
        yield return preferPlugin ? plugin : sandbox;
        yield return preferPlugin ? sandbox : plugin;

        var windowsApps = Path.Combine(_programFiles, "WindowsApps");
        string[] packages;
        try
        {
            packages = Directory.GetDirectories(windowsApps, "OpenAI.Codex_*", SearchOption.TopDirectoryOnly);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var package in packages.OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase))
        {
            yield return Path.Combine(package, "app", "resources", "codex.exe");
        }
    }

    private static bool VerifyOpenAiPublisher(string path)
    {
        if (!OperatingSystem.IsWindows() || !VerifyAuthenticode(path))
        {
            return false;
        }

        try
        {
            using var signedCertificate = X509Certificate.CreateFromSignedFile(path);
            using var certificate = new X509Certificate2(signedCertificate);
            return certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false)
                .Equals("OpenAI OpCo, LLC", StringComparison.Ordinal);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool VerifyAuthenticode(string path)
    {
        var fileInfo = new WinTrustFileInfo(path);
        var fileInfoPointer = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
        var trustDataPointer = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPointer, fDeleteOld: false);
            var trustData = new WinTrustData(fileInfoPointer);
            trustDataPointer = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustData>());
            Marshal.StructureToPtr(trustData, trustDataPointer, fDeleteOld: false);
            var policy = WinTrustActionGenericVerifyV2;
            return WinVerifyTrust(new IntPtr(-1), ref policy, trustDataPointer) == 0;
        }
        finally
        {
            if (trustDataPointer != IntPtr.Zero)
            {
                Marshal.DestroyStructure<WinTrustData>(trustDataPointer);
                Marshal.FreeCoTaskMem(trustDataPointer);
            }

            Marshal.DestroyStructure<WinTrustFileInfo>(fileInfoPointer);
            Marshal.FreeCoTaskMem(fileInfoPointer);
        }
    }

    private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern uint WinVerifyTrust(IntPtr window, ref Guid actionId, IntPtr trustData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private readonly struct WinTrustFileInfo(string filePath)
    {
        public readonly uint StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>();
        [MarshalAs(UnmanagedType.LPWStr)]
        public readonly string FilePath = filePath;
        public readonly IntPtr FileHandle = IntPtr.Zero;
        public readonly IntPtr KnownSubject = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private readonly struct WinTrustData(IntPtr fileInfo)
    {
        public readonly uint StructSize = (uint)Marshal.SizeOf<WinTrustData>();
        public readonly IntPtr PolicyCallbackData = IntPtr.Zero;
        public readonly IntPtr SipClientData = IntPtr.Zero;
        public readonly uint UiChoice = 2; // WTD_UI_NONE
        public readonly uint RevocationChecks = 1; // WTD_REVOKE_WHOLECHAIN
        public readonly uint UnionChoice = 1; // WTD_CHOICE_FILE
        public readonly IntPtr FileInfo = fileInfo;
        public readonly uint StateAction = 0; // WTD_STATEACTION_IGNORE
        public readonly IntPtr StateData = IntPtr.Zero;
        [MarshalAs(UnmanagedType.LPWStr)]
        public readonly string? UrlReference = null;
        public readonly uint ProviderFlags = 0x40; // WTD_REVOCATION_CHECK_CHAIN
        public readonly uint UiContext = 0;
    }
}
