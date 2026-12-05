param([Parameter(Mandatory = $true)][string]$Compiler)
$ErrorActionPreference = 'Stop'
trap {
    Write-Host $_.ScriptStackTrace
    throw $_
}
$repo = Split-Path -Parent $PSScriptRoot
$work = Join-Path $repo ('artifacts/installer-test-' + [guid]::NewGuid().ToString('N'))
Expand-Archive -LiteralPath (Join-Path $repo 'artifacts/WhereFrom-0.6.0-win-x64.zip') -DestinationPath $work
$package = Join-Path $work 'WhereFrom-win-x64'
& $Compiler "/DInstallerTest" "/DPackageDir=$package" "/DOutputDir=$work" (Join-Path $repo 'installer/WhereFrom.iss')
if ($LASTEXITCODE -ne 0) { throw 'Test installer compilation failed.' }
$setup = Join-Path $work 'WhereFrom-InstallerTest.exe'
$install = Join-Path $work ('Installed ' + [char]0x4e2d + [char]0x6587)
$testRoot = 'Software\WhereFrom\InstallerTest'
if ([Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($testRoot)) { throw 'Test registry key already exists; refusing to overwrite it.' }
$userEnvironment = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment')
$rawOption = [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames
$realPath = $userEnvironment.GetValue('Path', $null, $rawOption)
$realKind = if ($null -ne $realPath) { $userEnvironment.GetValueKind('Path') } else { $null }
$userEnvironment.Dispose()
$database = Join-Path $env:LOCALAPPDATA 'WhereFrom\wherefrom.db'
$databaseHash = if (Test-Path -LiteralPath $database) { (Get-FileHash -LiteralPath $database -Algorithm SHA256).Hash } else { $null }
$gui = Join-Path $install 'WhereFrom Desktop.exe'
$legacyGui = Join-Path $install 'GUI\WhereFrom.App.exe'
$cliDirectory = Join-Path $install 'CLI'
$cli = Join-Path $cliDirectory 'wherefrom.exe'
$legacyCli = Join-Path $install 'wherefrom.exe'
$legacyShortcut = Join-Path $install 'WhereFrom (Desktop App).lnk'
$startShortcut = Join-Path $install 'TestShortcuts\Start Menu\WhereFrom.lnk'
$desktopShortcut = Join-Path $install 'TestShortcuts\Desktop\WhereFrom.lnk'
# Read and create test fixtures using the Unicode Shell Link interface.
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

public static class WhereFromTestShortcut
{
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCommand);
        void SetShowCmd(int showCommand);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathName(string path, StringBuilder longPath, uint capacity);

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        string full = System.IO.Path.GetFullPath(path);
        var buffer = new StringBuilder(32768);
        uint count = GetLongPathName(full, buffer, (uint)buffer.Capacity);
        return (count > 0 && count < buffer.Capacity ? buffer.ToString() : full).TrimEnd('\\');
    }

    public static void WriteFixture(string path, string target, string directory)
    {
        Type type = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), true);
        object instance = Activator.CreateInstance(type);
        try
        {
            var link = (ShellLinkW)instance;
            link.SetPath(target);
            link.SetWorkingDirectory(directory);
            ((IPersistFile)instance).Save(path, true);
        }
        finally { Marshal.FinalReleaseComObject(instance); }
    }

    public static string[] Read(string path)
    {
        Type type = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), true);
        object instance = Activator.CreateInstance(type);
        try
        {
            ((IPersistFile)instance).Load(path, 0);
            var link = (ShellLinkW)instance;
            var target = new StringBuilder(32768);
            var directory = new StringBuilder(32768);
            var arguments = new StringBuilder(32768);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 4);
            link.GetWorkingDirectory(directory, directory.Capacity);
            link.GetArguments(arguments, arguments.Capacity);
            return new[] { target.ToString(), directory.ToString(), arguments.ToString() };
        }
        finally { Marshal.FinalReleaseComObject(instance); }
    }
}
"@
function Assert-GuiShortcut([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Missing shortcut: $Path" }
    $target, $workingDirectory, $arguments = [WhereFromTestShortcut]::Read($Path)
    $expectedDirectory = Split-Path -Parent $gui
    if ([WhereFromTestShortcut]::NormalizePath($target) -ine [WhereFromTestShortcut]::NormalizePath($gui) -or
        [WhereFromTestShortcut]::NormalizePath($workingDirectory) -ine [WhereFromTestShortcut]::NormalizePath($expectedDirectory) -or
        $arguments) {
        throw "Invalid shortcut [$Path]: target [$target], working directory [$workingDirectory], arguments [$arguments]; expected [$gui] in [$expectedDirectory] with no arguments."
    }
}
function Run-Setup {
    param([switch]$UsePreviousDirectory, [switch]$DesktopIcon, [ValidateSet('', 'en', 'zhcn')][string]$Language = '')
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    if (-not $UsePreviousDirectory) { $arguments += ('/DIR="' + $install + '"') }
    if ($DesktopIcon -and -not $UsePreviousDirectory) { $arguments += '/TASKS=desktopicon' }
    if ($Language) { $arguments += "/LANG=$Language" }
    $p = Start-Process -FilePath $setup -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "Setup failed: $($p.ExitCode)" }
    Assert-GuiShortcut $startShortcut
    if ($DesktopIcon) {
        Assert-GuiShortcut $desktopShortcut
    } elseif (Test-Path -LiteralPath $desktopShortcut) {
        throw 'Desktop shortcut was created without opting in.'
    }

    $menu = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$testRoot\Classes\*\shell\WhereFrom")
    $menuCommand = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$testRoot\Classes\*\shell\WhereFrom\command")
    try {
        $expectedMenuLabel = if ($Language -eq 'zhcn') { '查看文件来源 (WhereFrom)' } else { 'Check file origin (WhereFrom)' }
        $expectedCommand = '"' + $gui + '" "%1"'
        if ($null -eq $menu -or $null -eq $menuCommand -or
            $menu.GetValue('') -cne $expectedMenuLabel -or
            $menu.GetValue('MultiSelectModel') -cne 'Single' -or
            $menuCommand.GetValue('') -cne $expectedCommand) {
            throw 'Explorer file-menu registration or quoted file parameter is wrong.'
        }
    } finally {
        if ($null -ne $menu) { $menu.Dispose() }
        if ($null -ne $menuCommand) { $menuCommand.Dispose() }
    }
    foreach ($relative in @('WhereFrom Desktop.exe', 'GUI\WhereFrom.App.exe', 'CLI\wherefrom.exe')) {
        if (-not (Test-Path -LiteralPath (Join-Path $install $relative))) { throw "Missing installed $relative" }
    }
}
function Run-Uninstall {
    $p = Start-Process -FilePath (Join-Path $install 'unins000.exe') -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') -WindowStyle Hidden -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "Uninstall failed: $($p.ExitCode)" }
    foreach ($shortcut in @($startShortcut, $desktopShortcut)) {
        if (Test-Path -LiteralPath $shortcut) { throw "Shortcut remained after uninstall: $shortcut" }
    }
    $menu = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$testRoot\Classes\*\shell\WhereFrom")
    if ($null -ne $menu) { $menu.Dispose(); throw 'Explorer file-menu registration remained after uninstall.' }

}

function BrowserFixtureKey([string]$Browser) {
    return "$testRoot\${Browser}NativeMessagingHosts\org.wherefrom.provenance"
}
function Assert-BrowserFixture([string]$Browser, [AllowNull()][object]$Expected) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey((BrowserFixtureKey $Browser))
    try {
        $actual = if ($key) { $key.GetValue('', $null) } else { $null }
        if ($actual -cne $Expected) { throw "$Browser Native Host registration changed unexpectedly." }
    } finally { if ($key) { $key.Dispose() } }
}
function Add-LegacyBrowserFixture([bool]$ModifyEdge) {
    $folder = Join-Path $install 'NativeHost'
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    $hostExe = (Join-Path $folder 'WhereFrom.NativeHost.exe').Replace('\', '\\')
    $generated = '{"name":"org.wherefrom.provenance","description":"WhereFrom browser download provenance","path":"' +
        $hostExe + '","type":"stdio","allowed_origins":["chrome-extension://ggdgeholjgmlijgfpnmdggbofkofjhlp/"]}'
    foreach ($browser in @('Chrome', 'Edge')) {
        $path = Join-Path $folder ('native-host-' + $browser.ToLowerInvariant() + '.json')
        $text = if ($browser -eq 'Edge' -and $ModifyEdge) { 'User-edited manifest' } else { $generated }
        [IO.File]::WriteAllText($path, $text, [Text.UTF8Encoding]::new($false))
        $registry = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey((BrowserFixtureKey $browser))
        try { $registry.SetValue('', $path) } finally { $registry.Dispose() }
    }
    $state = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$testRoot\State", $true)
    try { $state.SetValue('PreviouschromeHost', 'C:\PreviouslyRegistered\host.json') }
    finally { $state.Dispose() }
}
function Assert-RetiredBrowserFixture([bool]$ModifyEdge) {
    $folder = Join-Path $install 'NativeHost'
    $chromeManifest = Join-Path $folder 'native-host-chrome.json'
    $edgeManifest = Join-Path $folder 'native-host-edge.json'
    Assert-BrowserFixture 'Chrome' 'C:\PreviouslyRegistered\host.json'
    if (Test-Path -LiteralPath $chromeManifest) { throw 'Unmodified installer-owned Chrome manifest remained.' }
    if ($ModifyEdge) {
        Assert-BrowserFixture 'Edge' $edgeManifest
        if ([IO.File]::ReadAllText($edgeManifest) -cne 'User-edited manifest') { throw 'User-edited manifest did not survive.' }
    } else {
        Assert-BrowserFixture 'Edge' $null
        if (Test-Path -LiteralPath $edgeManifest) { throw 'Unmodified installer-owned Edge manifest remained.' }
    }
}
try {
    foreach ($kind in @([Microsoft.Win32.RegistryValueKind]::String, [Microsoft.Win32.RegistryValueKind]::ExpandString)) {
        $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("$testRoot\Environment")
        try {
            $oldHost = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("$testRoot\ChromeNativeMessagingHosts\org.wherefrom.provenance")
            $oldHost.SetValue('', 'C:\PreviouslyRegistered\host.json')
            $oldHost.Dispose()
            $original = '%USERPROFILE%\existing;;C:\Keep This\;'
            $key.SetValue('Path', $original, $kind)
            $desktopSelected = $kind -eq [Microsoft.Win32.RegistryValueKind]::ExpandString
            $initialLanguage = if ($desktopSelected) { 'zhcn' } else { '' }
            Run-Setup -DesktopIcon:$desktopSelected -Language $initialLanguage
            Assert-BrowserFixture 'Chrome' 'C:\PreviouslyRegistered\host.json'
            Assert-BrowserFixture 'Edge' $null
            foreach ($relative in @('NativeHost', 'extension', 'BROWSER-SETUP.txt', 'register-native-host.ps1', 'unregister-native-host.ps1')) {
                if (Test-Path -LiteralPath (Join-Path $install $relative)) { throw "Obsolete component installed: $relative" }
            }
            $sample = Join-Path $work '右键 样本.txt'
            [IO.File]::WriteAllText($sample, 'Explorer argument smoke test')
            & (Join-Path $repo 'scripts/smoke-test-gui.ps1') -Executable $legacyGui -FilePath $sample
            $expected = $original + ';' + $cliDirectory
            if ($key.GetValue('Path', '', $rawOption) -cne $expected -or $key.GetValueKind('Path') -ne $kind) { throw 'PATH text/type not preserved.' }
            $reinstallLanguage = if ($desktopSelected) { '' } else { 'zhcn' }
            $legacyShortcutHash = $null
            if (-not $desktopSelected) {
                # Model the previous layout under this already-registered test install (same version).
                Copy-Item -LiteralPath $cli -Destination $legacyCli
                [WhereFromTestShortcut]::WriteFixture($legacyShortcut, $legacyGui, (Split-Path -Parent $legacyGui))
                $legacyShortcutHash = (Get-FileHash -LiteralPath $legacyShortcut).Hash
                $state = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$testRoot\State", $true)
                $menu = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$testRoot\Classes\*\shell\WhereFrom", $true)
                $legacyCommand = $menu.OpenSubKey('command', $true)
                try {
                    $state.SetValue('AddedPath', $install)
                    $state.DeleteValue('ExplorerCommand')
                    $menu.SetValue('Icon', $legacyGui)
                    $legacyCommand.SetValue('', ('"' + $legacyGui + '" "%1"'))
                } finally { $state.Dispose(); $menu.Dispose(); $legacyCommand.Dispose() }
                $key.SetValue('Path', ($original + ';' + $install + ';C:\AfterOldRoot'), $kind)
                $expected += ';C:\AfterOldRoot'
            }
            Add-LegacyBrowserFixture -ModifyEdge:$desktopSelected
            Run-Setup -UsePreviousDirectory -DesktopIcon:$desktopSelected -Language $reinstallLanguage
            Assert-RetiredBrowserFixture -ModifyEdge:$desktopSelected
            if ($key.GetValue('Path', '', $rawOption) -cne $expected) { throw 'Reinstall changed PATH order or duplicated entries.' }
            if (Test-Path -LiteralPath $legacyCli) {
                throw 'Installer-owned obsolete root CLI remained after the migration.'
            }
            if (Test-Path -LiteralPath $legacyShortcut) {
                # Legacy shortcut cleanup is conservative: if the installer cannot
                # establish ownership, preserving the still-working link is safe.
                $oldTarget, $oldDirectory, $oldArguments = [WhereFromTestShortcut]::Read($legacyShortcut)
                if (-not $legacyShortcutHash -or (Get-FileHash -LiteralPath $legacyShortcut).Hash -ne $legacyShortcutHash -or
                    [WhereFromTestShortcut]::NormalizePath($oldTarget) -ine [WhereFromTestShortcut]::NormalizePath($legacyGui) -or
                    [WhereFromTestShortcut]::NormalizePath($oldDirectory) -ine [WhereFromTestShortcut]::NormalizePath((Split-Path -Parent $legacyGui)) -or
                    $oldArguments -or -not (Test-Path -LiteralPath $legacyGui -PathType Leaf)) {
                    throw 'Retained legacy desktop shortcut was changed or no longer opens the GUI.'
                }
                # Remove only our byte-verified fixture before the next scenario.
                Remove-Item -LiteralPath $legacyShortcut
            }
            $uninstallKey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Uninstall\WhereFrom-InstallerTest_is1')
            try {
                if ($null -eq $uninstallKey -or $uninstallKey.GetValue('InstallLocation').TrimEnd('\') -cne $install) { throw 'Reinstall did not retain the custom installation directory.' }
            } finally { if ($null -ne $uninstallKey) { $uninstallKey.Dispose() } }
            & $cli --version
            if ($LASTEXITCODE -ne 0) { throw 'Installed executable failed.' }
            $start = [Diagnostics.ProcessStartInfo]::new("$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe", '-NoProfile -Command "wherefrom --version"')
            $start.UseShellExecute = $false
            $start.CreateNoWindow = $true
            $start.RedirectStandardOutput = $true
            $start.WorkingDirectory = $work
            $start.Environment['PATH'] = [Environment]::ExpandEnvironmentVariables($expected) + ';' + [Environment]::GetEnvironmentVariable('PATH', 'Machine')
            $child = [Diagnostics.Process]::Start($start)
            try {
                $version = $child.StandardOutput.ReadToEnd().Trim()
                $child.WaitForExit()
                if ($child.ExitCode -ne 0 -or $version -ne 'WhereFrom 0.6.0') { throw 'Bare command resolution from another directory failed.' }
            } finally { $child.Dispose() }
            [IO.File]::WriteAllText((Join-Path $install 'keep-user-file.txt'), 'preserve me')
            $key.SetValue('Path', $expected + ';C:\LaterAddition', $kind)
            Run-Uninstall
            Assert-RetiredBrowserFixture -ModifyEdge:$desktopSelected
            if ($desktopSelected) {
                # Remove only the verified test fixture before the next case.
                [IO.File]::Delete((Join-Path $install 'NativeHost\native-host-edge.json'))
                [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey((BrowserFixtureKey 'Edge'))
            }
            [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey((BrowserFixtureKey 'Chrome'))
            # Remove only the now-empty directory created for our fixture.
            [IO.Directory]::Delete((Join-Path $install 'NativeHost'), $false)
            $expectedRestored = $original
            $legacyShortcutHash = $null
            if (-not $desktopSelected) { $expectedRestored += ';C:\AfterOldRoot' }
            if ($key.GetValue('Path', '', $rawOption) -cne ($expectedRestored + ';C:\LaterAddition') -or $key.GetValueKind('Path') -ne $kind) { throw 'Uninstall damaged PATH.' }
            if (-not (Test-Path (Join-Path $install 'keep-user-file.txt'))) { throw 'Uninstall deleted an unrelated file.' }
            [IO.File]::Delete((Join-Path $install 'keep-user-file.txt'))
            Write-Output "PASS: $kind bilingual install/reinstall/uninstall, PATH preservation, unrelated-file preservation."
        } finally { $key.Dispose() }
    }
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("$testRoot\Environment")
    try {
        $original = 'C:\Keep;"' + $install.ToUpperInvariant() + '\";C:\Keep2'
        $key.SetValue('Path', $original, [Microsoft.Win32.RegistryValueKind]::String)
        New-Item -ItemType Directory -Path $install -Force | Out-Null
        [IO.File]::WriteAllText($legacyCli, 'Unrelated user-owned file')
        [IO.File]::WriteAllText($legacyShortcut, 'Unrelated user-owned file')
        $userCli = ';"' + $cliDirectory.ToUpperInvariant() + '\"'
        $key.SetValue('Path', ($original + $userCli), [Microsoft.Win32.RegistryValueKind]::String)
        Run-Setup
        if ($key.GetValue('Path', '', $rawOption) -cne ($original + $userCli)) { throw 'Pre-existing PATH changed during install.' }
        Run-Uninstall
        if ($key.GetValue('Path', '', $rawOption) -cne ($original + $userCli)) { throw 'Pre-existing PATH changed during uninstall.' }
        foreach ($userFile in @($legacyCli, $legacyShortcut)) {
            if ([IO.File]::ReadAllText($userFile) -cne 'Unrelated user-owned file') { throw 'Unrelated root file was changed.' }
            [IO.File]::Delete($userFile)
        }
        Write-Output 'PASS: pre-existing case/quote/trailing-slash entry is neither duplicated nor removed.'
        $key.DeleteValue('Path')
        Run-Setup
        if ($key.GetValue('Path') -cne $cliDirectory) { throw 'Absent PATH install failed.' }
        Run-Uninstall
        if ($key.GetValue('Path') -ne '') { throw 'Absent PATH uninstall failed.' }
        Write-Output 'PASS: previously absent user PATH.'
    } finally { $key.Dispose() }
} finally {
    # Only remove our isolated test registry subtree after uninstall has removed test application files.
    if (Test-Path (Join-Path $install 'unins000.exe')) { Run-Uninstall }
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($testRoot, $false)
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment')
    try {
        if ($key.GetValue('Path', $null, $rawOption) -cne $realPath) { throw 'Real user PATH changed!' }
        if ($null -ne $realKind -and $key.GetValueKind('Path') -ne $realKind) { throw 'Real user PATH type changed!' }
    } finally { $key.Dispose() }
    $currentHash = if (Test-Path -LiteralPath $database) { (Get-FileHash -LiteralPath $database -Algorithm SHA256).Hash } else { $null }
    if ($currentHash -cne $databaseHash) { throw 'User provenance database changed during installer test.' }
}
Write-Output 'PASS: all tests used isolated registry keys; real user PATH and provenance database unchanged.'
