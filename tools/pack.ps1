#Requires -Version 7.2
<#
.SYNOPSIS
    Packs Forge.AI.InterCom, checks the package, tries it as an installed tool, and puts it into the feed.

.DESCRIPTION
    The package's test and the release step (plan, chapter 19.5). Run it from a worktree, never from the main
    checkout (a built tree stalls the folder sync). Everything it builds, installs and runs lives in one scratch
    folder: its own NuGet package folder, CLI home, NuGet.Config, tool manifest and mailbox root. The user's own
    package folder, tool resolver cache, PATH and Documents are only read, to prove they stayed untouched.

    Every step prints one line with a fixed prefix; the first failure prints FAILED and exits with 1.

.PARAMETER Suffix
    local.<n> for a local build (<version>-local.<n>); left out for a release, which needs a clean working tree and
    FORGE_INTERCOM_FORBIDDEN_WORDS.

.PARAMETER Output
    The feed the package goes into after every check passed. Default: the main checkout's artifacts/ folder.

.PARAMETER KeepScratch
    Keeps the scratch folder, for a diagnosis.
#>
[CmdletBinding()]
param(
    [string] $Suffix,
    [string] $Output,
    [switch] $KeepScratch
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$PackageId = 'Forge.AI.InterCom'
$ToolKey = 'forge.ai.intercom'
$RepositoryUrl = 'https://github.com/JZO001/Forge.AI.InterCom'
$SourceLinkGuid = [guid]'CC110556-A091-4D38-9FEC-25AB9A351A6A'
$ExpectedEntries = @(
    '[Content_Types].xml', '_rels/.rels', "$PackageId.nuspec", 'README.md', 'logo.png'
    foreach ($tfm in 'net8.0', 'net10.0') {
        foreach ($file in 'DotnetToolSettings.xml', "$PackageId.deps.json", "$PackageId.dll", "$PackageId.pdb",
            "$PackageId.runtimeconfig.json") {
            "tools/$tfm/any/$file"
        }
    }
)

class StepFailure : System.Exception {
    StepFailure([string] $message) : base($message) {}
}

function Fail([string] $message) { throw [StepFailure]::new($message) }

function Say([string] $line) { [Console]::Out.WriteLine($line) }

# Runs a command to its end, with a deadline; returns its exit code and output lines.
function Invoke-Child {
    param(
        [string] $FileName,
        [string[]] $Arguments,
        [string] $WorkingDirectory,
        [int] $Seconds = 300
    )
    $process = Start-Child $FileName $Arguments $WorkingDirectory
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
        $outputTask = $process.StandardOutput.ReadToEndAsync()
        $errorTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($Seconds * 1000)) {
            Fail "$FileName $($Arguments -join ' ') did not end within $Seconds s"
        }
        # A grandchild that inherited the pipes could keep them open after the child ended: that wait has an end too.
        $left = [int][Math]::Max(1000, ($deadline - [DateTime]::UtcNow).TotalMilliseconds)
        $pipes = [System.Threading.Tasks.Task[]]@($outputTask, $errorTask)
        if (-not [System.Threading.Tasks.Task]::WaitAll($pipes, $left)) {
            Fail "$FileName $($Arguments -join ' ') ended, but its output did not close within $Seconds s"
        }
        $text = $outputTask.Result + $errorTask.Result
        [pscustomobject]@{
            ExitCode = $process.ExitCode
            Lines    = @($text -split "`r?`n" | Where-Object { $_ -ne '' })
        }
    }
    finally {
        Stop-Child $process
    }
}

function Start-Child([string] $FileName, [string[]] $Arguments, [string] $WorkingDirectory) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($FileName)
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    $info.WorkingDirectory = $WorkingDirectory
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = [System.Text.UTF8Encoding]::new($false)
    $info.StandardErrorEncoding = [System.Text.UTF8Encoding]::new($false)
    [System.Diagnostics.Process]::Start($info)
}

# Stops a process this script started, by the handle it holds, with the tool process it started in turn.
function Stop-Child([System.Diagnostics.Process] $process) {
    if ($null -eq $process) { return }
    try {
        if (-not $process.HasExited) { $process.Kill($true) }
    }
    catch [System.InvalidOperationException] { }
    $process.Dispose()
}

function Invoke-Tool {
    param([string[]] $Arguments, [string] $Repository, [int] $Seconds = 120)
    $result = Invoke-Child 'dotnet' (@('tool', 'run', 'forge-intercom') + $Arguments) $Repository $Seconds
    if ($result.ExitCode -ne 0) {
        Fail "forge-intercom $($Arguments -join ' ') exited with $($result.ExitCode): $($result.Lines -join ' | ')"
    }
    $result.Lines
}

function Expect-Line([string[]] $lines, [string] $pattern, [string] $what) {
    $found = @($lines | Where-Object { $_ -match $pattern })
    if ($found.Count -eq 0) { Fail "$what`: no line matches '$pattern' in: $($lines -join ' | ')" }
    $found[0]
}

# A watcher started as a process: its output lines are read as they come, with a deadline per wait.
function Start-Watcher([string] $Name, [string[]] $Arguments, [string] $Repository) {
    $process = Start-Child 'dotnet' (@('tool', 'run', 'forge-intercom') + $Arguments) $Repository
    [pscustomobject]@{
        Name    = $Name
        Process = $process
        Pending = $process.StandardOutput.ReadLineAsync()
        Errors  = $process.StandardError.ReadToEndAsync()
        Lines   = [System.Collections.Generic.List[string]]::new()
    }
}

function Wait-WatcherLine($watcher, [string] $pattern, [int] $Seconds = 60) {
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    $seen = 0
    while ($true) {
        for (; $seen -lt $watcher.Lines.Count; $seen++) {
            if ($watcher.Lines[$seen] -match $pattern) { return $watcher.Lines[$seen] }
        }
        $left = ($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($left -le 0) {
            Fail "$($watcher.Name): no line matched '$pattern' within $Seconds s: $($watcher.Lines -join ' | ')"
        }
        if ($null -eq $watcher.Pending) {
            Fail "$($watcher.Name) ended before a line matched '$pattern': $($watcher.Lines -join ' | ')"
        }
        if ($watcher.Pending.Wait([int][Math]::Min($left, 200))) {
            $line = $watcher.Pending.GetAwaiter().GetResult()
            if ($null -eq $line) { $watcher.Pending = $null }
            else {
                $watcher.Lines.Add($line)
                $watcher.Pending = $watcher.Process.StandardOutput.ReadLineAsync()
            }
        }
    }
}

# Sets an environment variable for the children (null removes it), keeping the caller's value to put back at the end.
# PowerShell passes $null to a .NET string parameter as an empty string, which would leave the variable set, empty.
function Set-Variable-ForChildren([string] $name, $value) {
    [System.Environment]::SetEnvironmentVariable($name, ($null -eq $value) ? [NullString]::Value : [string]$value)
}

function Set-Env([string] $name, $value) {
    if (-not $savedEnvironment.ContainsKey($name)) {
        $savedEnvironment[$name] = [System.Environment]::GetEnvironmentVariable($name)
    }
    Set-Variable-ForChildren $name $value
}

function Get-Sha256([byte[]] $bytes) { [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($bytes)) }

function Read-Entry([System.IO.Compression.ZipArchive] $zip, [string] $name) {
    $entry = $zip.GetEntry($name)
    if ($null -eq $entry) { Fail "the package has no $name" }
    $stream = $entry.Open()
    try {
        $memory = [System.IO.MemoryStream]::new()
        $stream.CopyTo($memory)
        , $memory.ToArray()
    }
    finally { $stream.Dispose() }
}

function Read-Text([System.IO.Compression.ZipArchive] $zip, [string] $name) {
    [System.Text.Encoding]::UTF8.GetString((Read-Entry $zip $name)).TrimStart([char]0xFEFF)
}

# The texts a byte array may hide a word or a path in: UTF-8, and UTF-16 at both alignments.
function Get-Texts([byte[]] $bytes) {
    $utf8 = [System.Text.UTF8Encoding]::new($false, $false)
    $utf8.GetString($bytes)
    [System.Text.Encoding]::Unicode.GetString($bytes)
    if ($bytes.Length -gt 1) { [System.Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) }
}

# The package's metadata names the author and the copyright holder, the invariant's one exception: those elements of
# the nuspec and of the core properties are left out of the name check, and nothing else of any entry.
function Remove-AuthorMetadata([string] $name, [byte[]] $bytes) {
    $paths = if ($name -eq "$PackageId.nuspec") {
        @('/n:package/n:metadata/n:authors', '/n:package/n:metadata/n:owners', '/n:package/n:metadata/n:copyright')
    }
    elseif ($name -like 'package/services/metadata/core-properties/*.psmdcp') { @('/cp:coreProperties/dc:creator') }
    else { return , $bytes }
    $document = [xml]::new()
    $document.PreserveWhitespace = $true
    $document.LoadXml([System.Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF))
    $namespaces = [System.Xml.XmlNamespaceManager]::new($document.NameTable)
    $namespaces.AddNamespace('n', $document.DocumentElement.NamespaceURI)
    $namespaces.AddNamespace('cp', 'http://schemas.openxmlformats.org/package/2006/metadata/core-properties')
    $namespaces.AddNamespace('dc', 'http://purl.org/dc/elements/1.1/')
    foreach ($path in $paths) {
        foreach ($node in @($document.SelectNodes($path, $namespaces))) { $node.InnerText = '' }
    }
    , [System.Text.Encoding]::UTF8.GetBytes($document.OuterXml)
}

function Find-Any([string[]] $texts, [string[]] $needles) {
    for ($index = 0; $index -lt $needles.Count; $index++) {
        foreach ($text in $texts) {
            if ($text.IndexOf($needles[$index], [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $index }
        }
    }
    -1
}

function Get-PdbFacts([byte[]] $pdb) {
    $provider = [System.Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbImage(
        [System.Collections.Immutable.ImmutableArray]::Create[byte]($pdb))
    try {
        $reader = $provider.GetMetadataReader()
        $documents = foreach ($handle in $reader.Documents) {
            $reader.GetString($reader.GetDocument($handle).Name)
        }
        $sourceLink = $null
        foreach ($handle in $reader.CustomDebugInformation) {
            $information = $reader.GetCustomDebugInformation($handle)
            if ($reader.GetGuid($information.Kind) -eq $SourceLinkGuid) {
                $sourceLink = [System.Text.Encoding]::UTF8.GetString($reader.GetBlobBytes($information.Value))
            }
        }
        [pscustomobject]@{ Documents = @($documents); SourceLink = $sourceLink }
    }
    finally { $provider.Dispose() }
}

function Get-CodeViewPath([byte[]] $dll) {
    $stream = [System.IO.MemoryStream]::new($dll)
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $paths = foreach ($entry in $pe.ReadDebugDirectory()) {
            if ($entry.Type -eq [System.Reflection.PortableExecutable.DebugDirectoryEntryType]::CodeView) {
                $pe.ReadCodeViewDebugDirectoryData($entry).Path
            }
        }
        @($paths)
    }
    finally { $pe.Dispose() }
}

function Get-Git([string[]] $arguments) {
    $result = & git @arguments 2>&1
    if ($LASTEXITCODE -ne 0) { Fail "git $($arguments -join ' ') failed: $result" }
    ($result | Out-String).Trim()
}

function Get-NewestSdk([string] $major) {
    $sdks = foreach ($line in (& dotnet --list-sdks)) {
        if ($line -match '^(\d+\.\d+\.\d+)\s') { [version]$Matches[1] }
    }
    @($sdks | Where-Object { $major -eq '' -or $_.Major -eq [int]$major } | Sort-Object -Descending)[0]
}

function Get-NewestRuntime {
    $runtimes = foreach ($line in (& dotnet --list-runtimes)) {
        if ($line -match '^Microsoft\.NETCore\.App (\d+\.\d+\.\d+) \[(.+)\]$') {
            [pscustomobject]@{ Version = [version]$Matches[1]; Folder = $Matches[2] }
        }
    }
    @($runtimes | Sort-Object Version -Descending)[0]
}

# The tool's resolver cache under a CLI home: the dll each installed version was resolved to.
function Get-ResolverEntries([string] $cliHome) {
    $root = Join-Path $cliHome '.dotnet/toolResolverCache'
    if (-not (Test-Path $root)) { return @() }
    foreach ($file in Get-ChildItem $root -Recurse -File -Filter $ToolKey) {
        Get-Content $file.FullName -Raw | ConvertFrom-Json
    }
}

function Get-FileState([string] $path) {
    if (Test-Path $path -PathType Leaf) { Get-Sha256 ([System.IO.File]::ReadAllBytes($path)) } else { 'absent' }
}

# What the user's own dotnet and NuGet state looks like, to prove a run left it as it was: the entries and times of the
# folders a dotnet or NuGet call without this script's variables would write into.
# The user's PATH as the registry holds it: unexpanded, with its kind. Expanded, it would read this script's own
# environment, which the script changes on the way (the fallback reviewer, 2026-12-14; plan, chapter 29).
function Get-UserPath {
    if (-not $IsWindows) { return [pscustomobject]@{ Kind = 'none'; Value = '' } }
    $key = Get-Item 'HKCU:\Environment'
    $value = $key.GetValue('Path', $null, 'DoNotExpandEnvironmentNames')
    if ($null -eq $value) { return [pscustomobject]@{ Kind = 'absent'; Value = '' } }
    [pscustomobject]@{ Kind = $key.GetValueKind('Path').ToString(); Value = $value }
}

# What changed in the user's PATH, or $null when nothing did.
function Get-PathChange($before, $after) {
    if ($after.Kind -ceq $before.Kind -and $after.Value -ceq $before.Value) { return $null }
    $old = @($before.Value -split ';' | Where-Object { $_ })
    $new = @($after.Value -split ';' | Where-Object { $_ })
    $added = @($new | Where-Object { $_ -notin $old })
    $removed = @($old | Where-Object { $_ -notin $new })
    $parts = @()
    if ($added.Count -gt 0) { $parts += 'added: ' + ($added -join '; ') }
    if ($removed.Count -gt 0) { $parts += 'removed: ' + ($removed -join '; ') }
    if ($parts.Count -eq 0) { $parts += "the same entries, their order, case or kind changed ($($after.Kind))" }
    $parts -join '; '
}

function Get-UserStateFingerprint([string] $cliHome, [string] $packages, [string] $httpCache) {
    $parts = foreach ($folder in @($packages, (Join-Path $cliHome '.dotnet'), $httpCache)) {
        if (Test-Path $folder -PathType Container) {
            "$folder|$((Get-Item $folder).LastWriteTimeUtc.Ticks)"
            foreach ($item in Get-ChildItem $folder -Force) { "$($item.Name)|$($item.LastWriteTimeUtc.Ticks)" }
        }
        else { "$folder|absent" }
    }
    $resolver = Join-Path $cliHome '.dotnet/toolResolverCache'
    if (Test-Path $resolver) {
        $parts += foreach ($file in Get-ChildItem $resolver -Recurse -File -Force) {
            "$($file.FullName)|$($file.LastWriteTimeUtc.Ticks)|$($file.Length)"
        }
    }
    $parts -join "`n"
}

# The tool's dll a running tool process was started with (its command line), and the runtime it loaded (the folder
# of its coreclr module); Windows only, like the tool's measurements.
function Get-LoadedRuntime([System.Diagnostics.Process] $launcher) {
    $queue = [System.Collections.Generic.Queue[int]]::new()
    $queue.Enqueue($launcher.Id)
    while ($queue.Count -gt 0) {
        $id = $queue.Dequeue()
        $commandLine = (Get-CimInstance Win32_Process -Filter "ProcessId = $id").CommandLine
        if ($commandLine -match "(?i)([A-Z]:[^`"]*?[\\/]$([regex]::Escape($PackageId))\.dll)") {
            $dll = $Matches[1]
            $clr = @((Get-Process -Id $id).Modules | Where-Object { $_.ModuleName -eq 'coreclr.dll' })
            if ($clr.Count -eq 0) { Fail 'the tool process has no coreclr module' }
            return [pscustomobject]@{
                Dll     = $dll
                Runtime = Split-Path (Split-Path $clr[0].FileName -Parent) -Leaf
            }
        }
        foreach ($child in Get-CimInstance Win32_Process -Filter "ParentProcessId = $id") {
            $queue.Enqueue([int]$child.ProcessId)
        }
    }
    Fail 'no running tool process found under the watcher'
}

# --- The run ------------------------------------------------------------------------------------------------------

$scratch = $null
$savedEnvironment = @{}
$watchers = [System.Collections.Generic.List[object]]::new()
$step = 'START'
$exitCode = 1
$userPathBefore = $null
$pathReported = $false
try {
    $repositoryRoot = Get-Git @('rev-parse', '--show-toplevel')
    $commonDir = Get-Git @('rev-parse', '--path-format=absolute', '--git-common-dir')
    $mainCheckout = Split-Path $commonDir -Parent
    if ([System.IO.Path]::GetFullPath($repositoryRoot) -eq [System.IO.Path]::GetFullPath($mainCheckout)) {
        Fail 'run it from a worktree, not from the main checkout'
    }
    if (-not $Output) { $Output = Join-Path $mainCheckout 'artifacts' }

    $release = -not $Suffix
    if (-not $release -and $Suffix -notmatch '^local\.[1-9][0-9]*$') { Fail "the suffix must be local.<n>, or left out for a release: $Suffix" }
    $head = Get-Git @('rev-parse', 'HEAD')
    if ($release -and (Get-Git @('status', '--porcelain', '--untracked-files=all'))) {
        Fail 'a release needs a clean working tree, untracked files included'
    }
    $forbidden = @(($env:FORGE_INTERCOM_FORBIDDEN_WORDS ?? '') -split '[,;]' |
        ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if ($release -and $forbidden.Count -eq 0) { Fail 'a release needs FORGE_INTERCOM_FORBIDDEN_WORDS' }

    $scratch = Join-Path ([System.IO.Path]::GetTempPath()) ('forge-intercom-pack-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $scratch | Out-Null

    # The environment of every child: nothing of the user's tool state, no mailbox outside the scratch folder.
    foreach ($name in [System.Environment]::GetEnvironmentVariables().Keys) {
        # MSBuild reads environment variables as properties, so an exported version would change the package.
        if ($name -like 'FORGE_INTERCOM_*' -or $name -in 'DOTNET_ROOT', 'DOTNET_ROLL_FORWARD', 'NUGET_PACKAGES',
            'DOTNET_CLI_HOME', 'NUGET_HTTP_CACHE_PATH', 'MSBuildSDKsPath', 'MSBUILD_EXE_PATH', 'Version',
            'VersionPrefix', 'VersionSuffix', 'PackageVersion', 'AssemblyVersion', 'FileVersion',
            'InformationalVersion', 'ContinuousIntegrationBuild', 'Configuration', 'ArtifactsPath') {
            Set-Env $name $null
        }
    }
    # A CLI home the SDK has not seen is its first use, and on Windows that adds <CLI home>\.dotnet\tools to the
    # user's PATH: three entries for every run, left behind when the scratch folder goes.
    # DOTNET_SKIP_FIRST_TIME_EXPERIENCE does not stop it, DOTNET_ADD_GLOBAL_TOOLS_TO_PATH does (measured on SDK
    # 11.0.101, 2026-12-14; plan, chapter 29).
    $quiet = @{
        DOTNET_CLI_TELEMETRY_OPTOUT = '1'; DOTNET_NOLOGO = '1'; DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
        DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'; DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
    }
    foreach ($pair in $quiet.GetEnumerator()) {
        Set-Env $pair.Key $pair.Value
    }
    $userCliHome = $savedEnvironment['DOTNET_CLI_HOME'] ?? [System.Environment]::GetFolderPath('UserProfile')
    $userPackages = $savedEnvironment['NUGET_PACKAGES'] ?? (Join-Path ([System.Environment]::GetFolderPath(
        'UserProfile')) '.nuget/packages')
    $userHttpCache = $savedEnvironment['NUGET_HTTP_CACHE_PATH'] ?? (Join-Path ([System.Environment]::GetFolderPath(
        'LocalApplicationData')) 'NuGet/v3-cache')
    $userResolver = Join-Path $userCliHome ".dotnet/toolResolverCache/1/$ToolKey"
    $userResolverBefore = Get-FileState $userResolver
    $userStateBefore = Get-UserStateFingerprint $userCliHome $userPackages $userHttpCache
    $documentsMailboxes = Join-Path ([System.Environment]::GetFolderPath('MyDocuments')) $PackageId
    $documentsBefore = Test-Path $documentsMailboxes
    $userPathBefore = Get-UserPath

    # 1. Pack.
    # The build has a package folder, a CLI home and an HTTP cache of its own, and writes under the scratch folder
    # only (the reviewer, letter 121); the installations below have theirs, with the scratch feed as their only source.
    $step = 'PACK'
    $build = Join-Path $scratch 'build'
    Set-Env 'NUGET_PACKAGES' (Join-Path $build 'packages')
    Set-Env 'DOTNET_CLI_HOME' (Join-Path $build 'clihome')
    Set-Env 'NUGET_HTTP_CACHE_PATH' (Join-Path $build 'http-cache')
    $packed = Join-Path $scratch 'packed'
    $project = Join-Path $repositoryRoot "src/$PackageId"
    [xml]$projectXml = Get-Content (Join-Path $project "$PackageId.csproj") -Raw
    $prefix = $projectXml.SelectSingleNode('/Project/PropertyGroup/VersionPrefix')?.InnerText
    if (-not $prefix) { Fail "the project file has no VersionPrefix" }
    $expectedVersion = $release ? $prefix : "$prefix-$Suffix"
    $packStarted = [DateTime]::UtcNow
    $packArguments = @('pack', $project, '-c', 'Release', '-o', $packed, '--artifacts-path',
        (Join-Path $build 'artifacts'), '--disable-build-servers', '-p:ContinuousIntegrationBuild=true', '--nologo')
    if (-not $release) { $packArguments += "-p:VersionSuffix=$Suffix" }
    $result = Invoke-Child 'dotnet' $packArguments $repositoryRoot 600
    if ($result.ExitCode -ne 0) { Fail "dotnet pack failed: $($result.Lines -join ' | ')" }
    $nupkg = @(Get-ChildItem $packed -Filter '*.nupkg')
    if ($nupkg.Count -ne 1) { Fail "dotnet pack made $($nupkg.Count) packages" }
    $nupkg = $nupkg[0]
    $version = $nupkg.Name.Substring($PackageId.Length + 1, $nupkg.Name.Length - $PackageId.Length - 7)
    if ($version -ne $expectedVersion) { Fail "the package is $version, not $expectedVersion" }
    $written = @(foreach ($folder in 'bin', 'obj') {
            $path = Join-Path $project $folder
            if (Test-Path $path) {
                Get-ChildItem $path -Recurse -File -Force | Where-Object { $_.LastWriteTimeUtc -ge $packStarted }
            }
        })
    if ($written.Count -gt 0) { Fail "the build wrote into the worktree: $($written[0].FullName)" }
    $packSdk = (Invoke-Child 'dotnet' @('--version') $repositoryRoot 60).Lines[0]
    Say "PACK $($nupkg.Name) commit=$($head.Substring(0, 7)) sdk=$packSdk, built under the scratch folder"

    $zip = [System.IO.Compression.ZipFile]::OpenRead($nupkg.FullName)
    try {
        # 2. Contents.
        $step = 'CONTENTS'
        $entries = @($zip.Entries | ForEach-Object FullName |
            Where-Object { $_ -notlike 'package/services/metadata/core-properties/*.psmdcp' })
        $missing = @($ExpectedEntries | Where-Object { $_ -notin $entries })
        $extra = @($entries | Where-Object { $_ -notin $ExpectedEntries })
        if ($missing -or $extra) { Fail "missing: $($missing -join ', '); not expected: $($extra -join ', ')" }
        [xml]$nuspec = Read-Text $zip "$PackageId.nuspec"
        $metadata = $nuspec.package.metadata
        $checks = [ordered]@{
            id         = $metadata.id -eq $PackageId
            version    = $metadata.version -eq $version
            licence    = $metadata.license.type -eq 'expression' -and $metadata.license.'#text' -eq 'Apache-2.0'
            readme     = $metadata.readme -eq 'README.md'
            icon       = $metadata.icon -eq 'logo.png'
            projectUrl = $metadata.projectUrl -eq $RepositoryUrl
            repository = $metadata.repository.url -eq $RepositoryUrl -and $metadata.repository.commit -eq $head
            type       = $metadata.packageTypes.packageType.name -eq 'DotnetTool'
        }
        $wrong = @($checks.Keys | Where-Object { -not $checks[$_] })
        if ($wrong) { Fail "the nuspec's $($wrong -join ', ') is wrong" }
        foreach ($tfm in 'net8.0', 'net10.0') {
            $config = Read-Text $zip "tools/$tfm/any/$PackageId.runtimeconfig.json" | ConvertFrom-Json
            if ($config.runtimeOptions.rollForward -ne 'Major') { Fail "$tfm's runtimeconfig does not roll forward" }
        }
        Say "CONTENTS $($entries.Count) entries, nuspec and both runtimeconfig files as expected"

        # 3. No machine path.
        $step = 'PATHS'
        $machinePaths = @($repositoryRoot, $mainCheckout, [System.Environment]::GetFolderPath('UserProfile')) |
            ForEach-Object { $_; $_.Replace('\', '/'); $_.Replace('/', '\') } | Select-Object -Unique
        # The deterministic build maps the repository to /_/ and the scratch build output to /_1/.
        $mappedRoot = '^/_\d*/'
        $rawRoot = $RepositoryUrl.Replace('https://github.com/', 'https://raw.githubusercontent.com/')
        $expectedSourceLink = "$rawRoot/$head/*"
        foreach ($tfm in 'net8.0', 'net10.0') {
            $dll = Read-Entry $zip "tools/$tfm/any/$PackageId.dll"
            $codeView = @(Get-CodeViewPath $dll)
            if ($codeView.Count -eq 0 -or @($codeView | Where-Object { $_ -notmatch $mappedRoot })) {
                Fail "$tfm's dll names its pdb by a machine path"
            }
            if ((Find-Any @(Get-Texts $dll) $machinePaths) -ge 0) { Fail "$tfm's dll contains a machine path" }
            $facts = Get-PdbFacts (Read-Entry $zip "tools/$tfm/any/$PackageId.pdb")
            if ($facts.Documents.Count -eq 0 -or @($facts.Documents | Where-Object { $_ -notmatch $mappedRoot })) {
                Fail "$tfm's pdb names a source file by a machine path"
            }
            $map = ($facts.SourceLink | ConvertFrom-Json).documents
            if ($null -eq $facts.SourceLink -or $map.'/_/*' -ne $expectedSourceLink) {
                Fail "$tfm's pdb has no Source Link record for this commit"
            }
        }
        Say 'PATHS no machine path in the dlls and pdbs; Source Link maps /_/ to the repository at this commit'

        # 4. No name.
        $step = 'NAMES'
        if ($forbidden.Count -eq 0) {
            Say 'NAMES SKIPPED: FORGE_INTERCOM_FORBIDDEN_WORDS is not set (a local build)'
        }
        else {
            foreach ($name in @($zip.Entries | ForEach-Object FullName)) {
                if ($name -eq 'logo.png') { continue }
                $bytes = Read-Entry $zip $name
                $texts = @(Get-Texts (Remove-AuthorMetadata $name $bytes))
                if ($name.EndsWith('.pdb')) {
                    $facts = Get-PdbFacts $bytes
                    $texts += $facts.Documents
                    $texts += $facts.SourceLink
                }
                $hit = Find-Any $texts $forbidden
                if ($hit -ge 0) { Fail "word $($hit + 1) of FORGE_INTERCOM_FORBIDDEN_WORDS is in $name" }
            }
            Say "NAMES none of the $($forbidden.Count) forbidden words in any entry"
        }

        $packageHashes = @{}
        foreach ($tfm in 'net8.0', 'net10.0') {
            $packageHashes[$tfm] = Get-Sha256 (Read-Entry $zip "tools/$tfm/any/$PackageId.dll")
        }
    }
    finally { $zip.Dispose() }

    # 5.-8. Installed, isolated, under each SDK.
    $feed = Join-Path $scratch 'feed'
    New-Item -ItemType Directory $feed | Out-Null
    Copy-Item $nupkg.FullName $feed
    $sdk8 = Get-NewestSdk '8'
    # The SDK picks the newest asset it can run: net10.0 from the 10 SDK on, net8.0 before (measured with 8, 9, 11).
    $newest = Get-NewestSdk ''
    $newestTfm = ($newest.Major -ge 10) ? 'net10.0' : 'net8.0'
    $targets = @([pscustomobject]@{ Name = 'newest'; Sdk = $newest; Tfm = $newestTfm })
    if ($null -ne $sdk8) { $targets += [pscustomobject]@{ Name = 'sdk8'; Sdk = $sdk8; Tfm = 'net8.0' } }
    else { Say 'TARGET SKIPPED: no .NET 8 SDK on this machine; the net8.0 asset runs only in the roll-forward step' }

    foreach ($target in $targets) {
        $run = Join-Path $scratch $target.Name
        $repository = Join-Path $run 'repo'
        $packages = Join-Path $run 'packages'
        $cliHome = Join-Path $run 'clihome'
        $mailboxes = Join-Path $run 'mailboxes'
        New-Item -ItemType Directory $repository, $packages, $cliHome, $mailboxes | Out-Null
        Set-Env 'NUGET_PACKAGES' $packages
        Set-Env 'DOTNET_CLI_HOME' $cliHome
        Set-Env 'NUGET_HTTP_CACHE_PATH' (Join-Path $run 'http-cache')
        Set-Env 'FORGE_INTERCOM_MAILBOX_ROOT' $mailboxes
        $config = Join-Path $repository 'NuGet.Config'
        Set-Content $config -Encoding utf8NoBOM -Value @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="scratch" value="$feed" />
  </packageSources>
</configuration>
"@
        Set-Content (Join-Path $repository 'global.json') -Encoding utf8NoBOM -Value (
            @{ sdk = @{ version = $target.Sdk.ToString(); rollForward = 'disable' } } | ConvertTo-Json)
        New-Item -ItemType Directory (Join-Path $repository '.config') | Out-Null
        Set-Content (Join-Path $repository '.config/dotnet-tools.json') -Encoding utf8NoBOM -Value (
            @{ version = 1; isRoot = $true; tools = @{} } | ConvertTo-Json)
        Get-Git @('init', '-q', $repository) | Out-Null

        # 5. Isolated, and proven so.
        $step = 'ISOLATION'
        $result = Invoke-Child 'dotnet' @('tool', 'install', '--local', $PackageId, '--version', $version,
            '--configfile', $config) $repository 300
        if ($result.ExitCode -ne 0) { Fail "dotnet tool install failed: $($result.Lines -join ' | ')" }
        $sdkUsed = (Invoke-Child 'dotnet' @('--version') $repository 60).Lines[0]
        Invoke-Tool @('help') $repository | Out-Null
        $entry = @(Get-ResolverEntries $cliHome | ForEach-Object { $_ } | Where-Object Version -eq $version)
        if ($entry.Count -ne 1) { Fail "the scratch resolver cache has $($entry.Count) entries for $version" }
        $resolved = [System.IO.Path]::GetFullPath($entry[0].PathToExecutable)
        $packagesPrefix = [System.IO.Path]::GetFullPath($packages) + [System.IO.Path]::DirectorySeparatorChar
        if (-not $resolved.StartsWith($packagesPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            Fail 'the resolver points outside the scratch package folder'
        }
        $asset = ($resolved.Replace('\', '/') -split '/tools/')[-1] -replace "/$PackageId\.dll$", ''
        $tfm = ($asset -split '/')[0]
        if ((Get-Sha256 ([System.IO.File]::ReadAllBytes($resolved))) -ne $packageHashes[$tfm]) {
            Fail "the resolved dll is not the one packed in this run"
        }
        if ((Get-FileState $userResolver) -ne $userResolverBefore) { Fail "the user's own resolver cache changed" }
        if (Test-Path (Join-Path $userPackages "$ToolKey/$version")) {
            Fail "the user's own package folder holds $version"
        }
        Say "ISOLATION sdk=$sdkUsed feed=scratch asset=tools/$asset, the packed dll; the user's caches untouched"

        # 6. The short commands.
        $step = 'COMMANDS'
        $lines = Invoke-Tool @('init') $repository
        if (@($lines | Where-Object { $_ -match '^(CONFLICT|ERROR|KEPT)\b' })) { Fail "init: $($lines -join ' | ')" }
        # The fallback reviewer the claude-code kit writes, and the guide's sentence that names it (plan, 23.5).
        $settingsFile = Join-Path $repository 'forge-intercom.json'
        $fallback = (Get-Content -Raw -LiteralPath $settingsFile | ConvertFrom-Json).fallbackReviewer
        if ($fallback -notlike 'a Fable subagent, *') { Fail "init wrote fallbackReviewer '$fallback'" }
        $guide = Get-Content -Raw -LiteralPath (Join-Path $repository 'AI/Forge.AI.InterCom/requester.md')
        if (-not $guide.Contains("The fallback reviewer is $fallback.")) {
            Fail 'requester.md does not name the fallback reviewer init wrote'
        }
        $lines = Invoke-Tool @('init', '--update') $repository
        if (@($lines | Where-Object { $_ -match '^(WROTE|UPDATED|KEPT|REMOVED|CONFLICT|ERROR)\b' })) {
            Fail "init --update changed something: $($lines -join ' | ')"
        }
        Expect-Line $lines '^UNCHANGED ' 'init --update' | Out-Null
        $lines = Invoke-Tool @('status') $repository
        $mailboxLine = Expect-Line $lines '^MAILBOX ' 'status'
        $mailbox = ($mailboxLine -replace '^MAILBOX ', '') -replace ' \([^)]*\)$', ''
        $mailboxesPrefix = [System.IO.Path]::GetFullPath($mailboxes) + [System.IO.Path]::DirectorySeparatorChar
        if (-not [System.IO.Path]::GetFullPath($mailbox).StartsWith($mailboxesPrefix,
                [StringComparison]::OrdinalIgnoreCase)) {
            Fail "the mailbox is outside the scratch folder: $mailbox"
        }
        Set-Content (Join-Path $repository 'draft.md') -Encoding utf8NoBOM -Value "# A trial request`n`nPlease answer."
        Set-Content (Join-Path $repository 'answer.md') -Encoding utf8NoBOM -Value "# A trial answer`n`nAnswered."
        $sent = Expect-Line (Invoke-Tool @('send', 'draft.md') $repository) '^SENT \S+' 'send'
        $request = ($sent -split ' ')[1]
        Expect-Line (Invoke-Tool @('respond', $request, '--receipt', 'Received.', '--progress', 'Still reviewing.') `
            $repository) '^SENT ' 'respond --receipt' | Out-Null
        $replyLine = Expect-Line (Invoke-Tool @('respond', $request, '--reply', 'answer.md') $repository) '^SENT ' `
            'respond --reply'
        $reply = ($replyLine -split ' ')[1]
        Expect-Line (Invoke-Tool @('wait', $request) $repository) "^REPLY $([regex]::Escape($reply))$" 'wait' |
            Out-Null
        Say ("COMMANDS init (the fallback reviewer), init --update (UNCHANGED), status, send, respond --receipt, " +
            "respond --reply, wait: REPLY")

        # 7. The watchers, as processes, with short times.
        $step = 'WATCHERS'
        foreach ($pair in @{ FORGE_INTERCOM_RECEIPT_SECONDS = '60'; FORGE_INTERCOM_REPLY_MINUTES = '0.1';
                FORGE_INTERCOM_PROGRESS_LEAD_SECONDS = '3'; FORGE_INTERCOM_PROGRESS_LIMIT = '1';
                FORGE_INTERCOM_POLL_MILLISECONDS = '200'; FORGE_INTERCOM_SETTLE_SECONDS = '0' }.GetEnumerator()) {
            Set-Env $pair.Key $pair.Value
        }
        $inbox = Start-Watcher 'inbox' @('inbox', '--minutes', '2') $repository
        $watchers.Add($inbox)
        $after = $reply.Substring(0, 2)
        $watch = Start-Watcher 'watch' @('watch', '--once', '--minutes', '2', '--after', $after) $repository
        $watchers.Add($watch)
        Wait-WatcherLine $inbox '^WATCHING ' | Out-Null
        Wait-WatcherLine $watch '^WATCHING ' | Out-Null
        $request = ((Expect-Line (Invoke-Tool @('send', 'draft.md') $repository) '^SENT \S+' 'send') -split ' ')[1]
        $requestPath = Join-Path $mailbox $request
        Wait-WatcherLine $inbox "^REQUEST $([regex]::Escape($request)) .*path=$([regex]::Escape($requestPath))$" |
            Out-Null
        $loaded = Get-LoadedRuntime $inbox.Process
        Expect-Line (Invoke-Tool @('respond', $request, '--receipt', 'Received.', '--progress', 'Still reviewing.') `
            $repository) '^SENT ' 'respond --receipt' | Out-Null
        Wait-WatcherLine $inbox "^PROGRESS \S+ for $([regex]::Escape($request)) " 30 | Out-Null
        $replyLine = Expect-Line (Invoke-Tool @('respond', $request, '--reply', 'answer.md') $repository) '^SENT ' `
            'respond --reply'
        $reply = ($replyLine -split ' ')[1]
        Wait-WatcherLine $watch "^NEW $([regex]::Escape($reply))" 30 | Out-Null
        if (-not $watch.Process.WaitForExit(10000)) { Fail 'watch --once did not end after its NEW line' }
        if ($watch.Process.ExitCode -ne 0) {
            Fail "watch --once exited with $($watch.Process.ExitCode): $($watch.Errors.Result)"
        }
        Expect-Line (Invoke-Tool @('wait', $request) $repository) "^REPLY $([regex]::Escape($reply))$" 'wait' |
            Out-Null
        foreach ($watcher in $watchers) { Stop-Child $watcher.Process }
        $watchers.Clear()
        foreach ($name in 'RECEIPT_SECONDS', 'REPLY_MINUTES', 'PROGRESS_LEAD_SECONDS', 'PROGRESS_LIMIT',
            'POLL_MILLISECONDS', 'SETTLE_SECONDS') {
            Set-Env "FORGE_INTERCOM_$name" $null
        }
        Say 'WATCHERS inbox: WATCHING, REQUEST with its path, PROGRESS; watch --once: WATCHING, NEW; wait: REPLY'

        # 8. The asset and the runtime that ran.
        $step = 'TARGET'
        # The whole path, not only the part after tools/: another folder's copy of the asset must not pass (the
        # reviewer, letter 121).
        $loadedDll = [System.IO.Path]::GetFullPath($loaded.Dll)
        if (-not [string]::Equals($loadedDll, $resolved, [StringComparison]::OrdinalIgnoreCase)) {
            Fail 'the running watcher did not load the dll the scratch resolver selected'
        }
        if ((Get-Sha256 ([System.IO.File]::ReadAllBytes($loadedDll))) -ne $packageHashes[$tfm]) {
            Fail 'the running watcher dll differs from the packed asset'
        }
        if (-not $asset.StartsWith($target.Tfm)) { Fail "SDK $sdkUsed ran tools/$asset, not the $($target.Tfm) asset" }
        Say "TARGET sdk=$sdkUsed asset=tools/$asset runtime=$($loaded.Runtime)"
    }

    # The roll-forward: the net8.0 asset on a host that has only the newest runtime.
    $step = 'ROLL-FORWARD'
    $runtime = Get-NewestRuntime
    $dotnetRoot = Split-Path $runtime.Folder -Parent | Split-Path -Parent
    $hostRoot = Join-Path $scratch 'host'
    $hostFrameworks = Join-Path $hostRoot 'shared/Microsoft.NETCore.App'
    New-Item -ItemType Directory (Join-Path $hostRoot 'host/fxr'), $hostFrameworks | Out-Null
    Copy-Item (Join-Path $dotnetRoot 'dotnet.exe') $hostRoot
    $fxr = @(Get-ChildItem (Join-Path $dotnetRoot 'host/fxr') -Directory |
        Sort-Object { [version]($_.Name -replace '-.*$', '') } -Descending)[0]
    Copy-Item $fxr.FullName (Join-Path $hostRoot 'host/fxr') -Recurse
    Copy-Item (Join-Path $runtime.Folder $runtime.Version.ToString()) $hostFrameworks -Recurse
    $net8 = Join-Path $scratch "newest/packages/$ToolKey/$version/tools/net8.0/any/$PackageId.dll"
    Set-Env 'DOTNET_ROOT' $hostRoot
    Set-Env 'DOTNET_MULTILEVEL_LOOKUP' '0'
    Set-Env 'FORGE_INTERCOM_MAILBOX_ROOT' (Join-Path $scratch 'newest/mailboxes')
    $result = Invoke-Child (Join-Path $hostRoot 'dotnet.exe') @($net8, 'status') (Join-Path $scratch 'newest/repo') 60
    Set-Env 'DOTNET_ROOT' $null
    Set-Env 'DOTNET_MULTILEVEL_LOOKUP' $null
    if ($result.ExitCode -ne 0) {
        Fail "the net8.0 asset did not run on $($runtime.Version) alone: $($result.Lines -join ' | ')"
    }
    Expect-Line $result.Lines '^MAILBOX ' 'status on the roll-forward host' | Out-Null
    Say "ROLL-FORWARD the net8.0 asset ran on a host with only runtime $($runtime.Version)"

    $step = 'ISOLATION'
    if ((Get-FileState $userResolver) -ne $userResolverBefore) { Fail "the user's own resolver cache changed" }
    if (-not $documentsBefore -and (Test-Path $documentsMailboxes)) { Fail 'a mailbox root appeared in Documents' }
    if ((Get-UserStateFingerprint $userCliHome $userPackages $userHttpCache) -ne $userStateBefore) {
        Fail ("the user's own package folder, CLI home or HTTP cache changed during the run (another dotnet " +
            'process may have written there: run it again)')
    }
    $pathChange = Get-PathChange $userPathBefore (Get-UserPath)
    if ($null -ne $pathChange) {
        $pathReported = $true
        Fail ("the user's PATH changed during the run ($pathChange). What the run added stays in the registry: " +
            'take it out by hand. If another program changed it, run it again')
    }
    Say ("ISOLATION the user's package folder, CLI home, resolver cache, HTTP cache, PATH and Documents as before " +
        'the run')

    # 9. Into the feed, last.
    $step = 'FEED'
    New-Item -ItemType Directory $Output -Force | Out-Null
    $destination = Join-Path $Output $nupkg.Name
    if (Test-Path $destination) { Fail "$($nupkg.Name) is already in the feed; a version carries one content" }
    # Under a name no NuGet client reads, then renamed without overwriting: the package appears whole, or not at all.
    $temporary = Join-Path $Output ".$($nupkg.Name).$([guid]::NewGuid().ToString('N')).tmp"
    try {
        [System.IO.File]::Copy($nupkg.FullName, $temporary, $false)
        [System.IO.File]::Move($temporary, $destination, $false)
    }
    catch [System.IO.IOException] {
        Fail "the package could not be put into the feed: $($_.Exception.Message)"
    }
    finally {
        if (Test-Path $temporary) { Remove-Item $temporary -Force -ErrorAction SilentlyContinue }
    }
    Say "FEED $destination"
    Say "DONE $($nupkg.Name)"
    $exitCode = 0
}
catch {
    $message = if ($_.Exception -is [StepFailure]) { $_.Exception.Message } else { $_.ToString() }
    Say "FAILED $step`: $message"
    $exitCode = 1
}
finally {
    foreach ($watcher in $watchers) { Stop-Child $watcher.Process }
    # A run that stopped before step 5 may have changed the PATH too: say so, once.
    if ($null -ne $userPathBefore -and -not $pathReported) {
        try {
            $pathChange = Get-PathChange $userPathBefore (Get-UserPath)
            if ($null -ne $pathChange) {
                Say "PATH-CHANGED the user's PATH changed during the run ($pathChange): take out by hand what it added"
            }
        }
        catch { Say "PATH-CHANGED the user's PATH could not be read again: $($_.Exception.Message)" }
    }
    foreach ($pair in $savedEnvironment.GetEnumerator()) { Set-Variable-ForChildren $pair.Key $pair.Value }
    if ($null -ne $scratch -and (Test-Path $scratch)) {
        if ($KeepScratch) { Say "SCRATCH $scratch" }
        else { Remove-Item $scratch -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

exit $exitCode
