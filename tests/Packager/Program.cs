using System.Diagnostics;
using System.IO;
using System.IO.Compression;

static string FindRepoRoot()
{
    foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
    {
        var dir = new DirectoryInfo(start);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "JoyDesk", "JoyDesk.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
    }
    throw new DirectoryNotFoundException("Could not locate JoyDesk repository root.");
}

string projectRoot = FindRepoRoot();
string joyDeskDir = Path.Combine(projectRoot, @"src\JoyDesk");
string appBinDir = Path.Combine(joyDeskDir, @"bin\Release\net11.0-windows");
string installerDir = Path.Combine(projectRoot, @"src\Installer");
string payloadZip = Path.Combine(installerDir, "payload.zip");
string publishDir = Path.Combine(installerDir, "publish");
string releasesDir = Path.Combine(projectRoot, "Releases");
string archiveDir = Path.Combine(releasesDir, "archive");
string outExe = Path.Combine(releasesDir, "JoyDesk-Setup-1.0.0.exe");

Directory.CreateDirectory(releasesDir);
Directory.CreateDirectory(archiveDir);

// Archive any older JoyDesk-Setup-*.exe sitting in Releases\
foreach (string existing in Directory.GetFiles(releasesDir, "JoyDesk-Setup-*.exe"))
{
    if (!existing.Equals(outExe, StringComparison.OrdinalIgnoreCase))
    {
        string dst = Path.Combine(archiveDir, Path.GetFileName(existing));
        File.Move(existing, dst, overwrite: true);
        Console.WriteLine($"Archived {Path.GetFileName(existing)} -> Releases\\archive\\");
    }
}

Console.WriteLine("=== Step 1: Pack JoyDesk 1.0.0 Release payload.zip ===");
if (File.Exists(payloadZip)) File.Delete(payloadZip);

string[] appFiles =
[
    "JoyDesk.exe",
    "JoyDesk.dll",
    "JoyDesk.runtimeconfig.json",
    "JoyDesk.deps.json"
];

using (var zip = ZipFile.Open(payloadZip, ZipArchiveMode.Create))
{
    foreach (string relPath in appFiles)
    {
        string src = Path.Combine(appBinDir, relPath);
        if (!File.Exists(src))
            throw new FileNotFoundException($"Missing Release binary/asset: {src}");
        string entryName = relPath.Replace('\\', '/');
        zip.CreateEntryFromFile(src, entryName, CompressionLevel.Optimal);
        Console.WriteLine($"  + {entryName} ({new FileInfo(src).Length:N0} bytes)");
    }

    string icoSrc = Path.Combine(joyDeskDir, @"Assets\JoyDesk.ico");
    if (!File.Exists(icoSrc))
        throw new FileNotFoundException($"Missing icon asset: {icoSrc}");
    zip.CreateEntryFromFile(icoSrc, "JoyDesk.ico", CompressionLevel.Optimal);
    Console.WriteLine($"  + JoyDesk.ico ({new FileInfo(icoSrc).Length:N0} bytes)");

    string pngSrc = Path.Combine(joyDeskDir, @"Assets\JoyDeskIcon.png");
    if (!File.Exists(pngSrc))
        throw new FileNotFoundException($"Missing PNG icon asset: {pngSrc}");
    zip.CreateEntryFromFile(pngSrc, "JoyDeskIcon.png", CompressionLevel.Optimal);
    Console.WriteLine($"  + JoyDeskIcon.png ({new FileInfo(pngSrc).Length:N0} bytes)");

    string manifestSrc = Path.Combine(joyDeskDir, @"Assets\JoyDesk.VisualElementsManifest.xml");
    if (!File.Exists(manifestSrc))
        throw new FileNotFoundException($"Missing VisualElementsManifest: {manifestSrc}");
    zip.CreateEntryFromFile(manifestSrc, "JoyDesk.VisualElementsManifest.xml", CompressionLevel.Optimal);
    Console.WriteLine($"  + JoyDesk.VisualElementsManifest.xml ({new FileInfo(manifestSrc).Length:N0} bytes)");
}
Console.WriteLine($"Created payload.zip ({new FileInfo(payloadZip).Length:N0} bytes)");

Console.WriteLine("\n=== Step 2: Publish Single-File JoyDeskSetup (win-x64) ===");
if (Directory.Exists(publishDir)) Directory.Delete(publishDir, recursive: true);

string csproj = Path.Combine(installerDir, "JoyDeskSetup.csproj");
string offlineCache = Path.Combine(Path.GetTempPath(), "nuget_pkgs");
string srcArg = Directory.Exists(offlineCache) ? $"--source \"{offlineCache}\"" : "";
var psi = new ProcessStartInfo("dotnet", $"publish \"{csproj}\" -c Release -r win-x64 --self-contained false {srcArg} -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o \"{publishDir}\"")
{
    RedirectStandardOutput = true,
    RedirectStandardError = true,
    UseShellExecute = false
};
psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
if (Directory.Exists(offlineCache))
    psi.Environment["NUGET_PACKAGES"] = offlineCache;
using (var proc = Process.Start(psi)!)
{
    Console.WriteLine(proc.StandardOutput.ReadToEnd());
    string err = proc.StandardError.ReadToEnd();
    proc.WaitForExit();
    if (!string.IsNullOrWhiteSpace(err)) Console.Error.WriteLine(err);
    if (proc.ExitCode != 0) throw new Exception($"dotnet publish failed with exit code {proc.ExitCode}");
}

Console.WriteLine("\n=== Step 3: Copy & Verify Single-File Installer ===");
string builtExe = Path.Combine(publishDir, "JoyDeskSetup.exe");
if (!File.Exists(builtExe)) throw new FileNotFoundException($"Missing published installer: {builtExe}");

File.Copy(builtExe, outExe, overwrite: true);
byte[] hdr = new byte[2];
using (var fs = File.OpenRead(outExe)) fs.ReadExactly(hdr, 0, 2);
if (hdr[0] != 'M' || hdr[1] != 'Z') throw new Exception("Invalid PE header in installer!");

var fi = new FileInfo(outExe);
Console.WriteLine($"[SUCCESS] Created {outExe}");
Console.WriteLine($"          Size: {fi.Length:N0} bytes ({fi.Length / 1024.0:F1} KB), Header: MZ");
