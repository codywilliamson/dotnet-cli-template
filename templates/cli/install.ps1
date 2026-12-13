# installs starter for the current user, no admin needed. three ways to run it:
#   irm https://raw.githubusercontent.com/codywilliamson/starter/main/install.ps1 | iex
#   & ([scriptblock]::Create((irm https://raw.githubusercontent.com/codywilliamson/starter/main/install.ps1))) -Version 1.2.3 -Force
#   .\install.ps1 -Uninstall
# params: -Version 1.2.3, -InstallDir <dir>, -Force (reinstall), -NoPath (leave PATH alone), -Uninstall
# env fallbacks, a param wins: STARTER_VERSION, STARTER_INSTALL_DIR, STARTER_FORCE=1, STARTER_NO_PATH=1
# GITHUB_TOKEN, when set and this is PowerShell 7+, is sent to api.github.com only (raises the rate limit), never to a download host
# keep this file ascii: windows powershell 5.1 reads a file without a BOM as ansi
# no param block on purpose: under iex a param block would overwrite the caller's $Version, $Force and friends,
# so the arguments are read from $args by hand and everything else lives in a child scope
& {
    param([string[]]$Raw, [bool]$OwnFile)
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

    $repo = 'codywilliamson/starter'
    $releasesPage = "https://github.com/$repo/releases"
    $exeName = 'starter.exe'
    $shippedNames = @('starter.exe', 'starter.pdb')
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $esc = [string][char]27
    $versionPattern = '^v?[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$'

    # -Name value, -Name:value, and switches as -Name or -Name:$false. anything else is a usage error
    $Version = $null; $InstallDir = $null; $paramForce = $null; $paramNoPath = $null; $Uninstall = $false
    $unknown = New-Object System.Collections.ArrayList
    for ($i = 0; $i -lt $Raw.Count; $i++) {
        $token = [string]$Raw[$i]
        if (-not $token.StartsWith('-') -or $token.Length -lt 2) { [void]$unknown.Add($token); continue }
        $body = $token.Substring(1)
        $inline = $null
        $colon = $body.IndexOf(':')
        if ($colon -ge 0) { $inline = $body.Substring($colon + 1); $body = $body.Substring(0, $colon) }
        $flagOn = $inline -notin @('false', '0', '$false')
        switch ($body.ToLowerInvariant()) {
            'force' { $paramForce = $flagOn }
            'nopath' { $paramNoPath = $flagOn }
            'uninstall' { $Uninstall = $flagOn }
            { $_ -in @('version', 'installdir') } {
                $value = $inline
                if ($null -eq $value) {
                    if ($i + 1 -lt $Raw.Count) { $i++; $value = [string]$Raw[$i] } else { [void]$unknown.Add("$token (needs a value)"); continue }
                }
                if ($body -ieq 'version') { $Version = $value } else { $InstallDir = $value }
            }
            default { [void]$unknown.Add($token) }
        }
    }
    $verb = if ($Uninstall) { 'uninstall' } else { 'install' }

    # ---- output: pretty on a VT terminal, plain for CI, redirects and agents ----

    function Test-Flag($value) { return ([string]$value).Trim() -notin @('', '0', 'false', 'no', 'off') }

    function Test-Terminal {
        try { return [bool]$Host.UI.SupportsVirtualTerminal } catch { return $false }
    }

    function Test-Utf8Console {
        try { return [Console]::OutputEncoding.CodePage -eq 65001 } catch { return $false }
    }

    $isAgent = $false
    foreach ($agentVar in @('CLAUDECODE', 'CODEX_SANDBOX', 'CODEX_SANDBOX_NETWORK_DISABLED')) {
        if ([Environment]::GetEnvironmentVariable($agentVar)) { $isAgent = $true }
    }
    $mode = 'pretty'
    if ($isAgent) { $mode = 'agent' }
    elseif ($env:CI -or [Console]::IsOutputRedirected -or -not (Test-Terminal)) { $mode = 'plain' }
    $pretty = $mode -eq 'pretty'
    $color = $pretty -and -not $env:NO_COLOR
    $glyphOk = 'ok'; $glyphFail = 'x'
    if ($pretty -and (Test-Utf8Console)) { $glyphOk = [string][char]0x2713; $glyphFail = [string][char]0x2717 }

    function Get-Clean([string]$text) { return ([regex]::Replace($text, '[\x00-\x1F\x7F]+', ' ')).Trim() }

    function Format-Style([string]$code, [string]$text) {
        if ($color) { return "$esc[${code}m$text$esc[0m" }
        return $text
    }

    function Format-Duration([TimeSpan]$span) {
        if ($span.TotalSeconds -lt 1) { return ([int][math]::Round($span.TotalMilliseconds)).ToString($inv) + 'ms' }
        if ($span.TotalSeconds -lt 60) { return $span.TotalSeconds.ToString('0.0', $inv) + 's' }
        return ([int][math]::Floor($span.TotalMinutes)).ToString($inv) + 'm' + $span.Seconds.ToString('00', $inv) + 's'
    }

    function Format-Size([long]$bytes) {
        if ($bytes -lt 1KB) { return "$bytes B" }
        if ($bytes -lt 1MB) { return ($bytes / 1KB).ToString('0.0', $inv) + ' KB' }
        return ($bytes / 1MB).ToString('0.0', $inv) + ' MB'
    }

    function Write-Out([string]$text) { Write-Host $text }

    function Write-Err([string]$text) { [Console]::Error.WriteLine($text) }

    function Write-Title([string]$title, $facts) {
        if ($pretty) { Write-Out (Format-Style '1' (Get-Clean $title)) } else { Write-Out (Get-Clean $title) }
        foreach ($fact in $facts) {
            $label = $fact[0].PadRight(12)
            if ($pretty) { Write-Out ('  ' + (Format-Style '2' $label) + ' ' + (Get-Clean $fact[1])) }
            else { Write-Out ('  ' + $label + ' ' + (Get-Clean $fact[1])) }
        }
        if ($pretty) { Write-Out ' ' }
    }

    function Write-Pending([string]$name) {
        if ($pretty) { Write-Host -NoNewline (Format-Style '2' ("> $name...")) }
    }

    function Clear-Pending {
        if ($pretty) { Write-Host -NoNewline ([string][char]13 + $esc + '[2K') }
    }

    function Write-StepLine([string]$name, [string]$state, [TimeSpan]$elapsed, $step) {
        $time = Format-Duration $elapsed
        $detail = if ($step.Detail) { Get-Clean $step.Detail } else { '' }
        if ($pretty) {
            $label = $name.PadRight(12)
            if ($state -eq 'skip') {
                Write-Out (Format-Style '2' ("- $label " + ''.PadLeft(6) + '  skipped: ' + (Get-Clean $step.Skip)))
            }
            elseif ($state -eq 'fail') {
                Write-Out ((Format-Style '31' $glyphFail) + " $label " + (Format-Style '2' $time.PadLeft(6)))
            }
            else {
                $tail = if ($detail) { '  ' + (Format-Style '2' $detail) } else { '' }
                Write-Out ((Format-Style '32' $glyphOk) + " $label " + (Format-Style '2' $time.PadLeft(6)) + $tail)
            }
            foreach ($note in $step.Notes) { Write-Out ('    ' + (Format-Style '2' (Get-Clean $note))) }
        }
        else {
            if ($state -eq 'skip') { Write-Out ("- $name (skipped: " + (Get-Clean $step.Skip) + ')') }
            elseif ($state -eq 'fail') { Write-Out "FAILED $name ($time)" }
            else {
                $tail = if ($detail) { "  $detail" } else { '' }
                Write-Out "ok $name ($time)$tail"
            }
            foreach ($note in $step.Notes) { Write-Out ('     ' + (Get-Clean $note)) }
        }
    }

    function Write-Finish([string]$headline, [TimeSpan]$elapsed, [string[]]$hints) {
        $time = Format-Duration $elapsed
        if ($pretty) {
            Write-Out ' '
            Write-Out ((Format-Style '32;1' ($glyphOk + ' ' + (Get-Clean $headline))) + ' ' + (Format-Style '2' "in $time"))
        }
        else { Write-Out ('done: ' + (Get-Clean $headline) + " ($time)") }
        foreach ($hint in $hints) {
            if ($pretty) { Write-Out ('  ' + (Format-Style '2' (Get-Clean $hint))) } else { Write-Out ('  ' + (Get-Clean $hint)) }
        }
    }

    function Write-Failure([string]$message, [string]$hint) {
        $text = "${verb}: " + (Get-Clean $message)
        if ($pretty) {
            Write-Err (Format-Style '31;1' "$glyphFail $text")
            if ($hint) { Write-Err ('  ' + (Format-Style '2' (Get-Clean $hint))) }
        }
        else {
            Write-Err $text
            if ($hint) { Write-Err ('  ' + (Get-Clean $hint)) }
        }
    }

    # an expected failure: message, an optional hint and the exit code (2 = usage)
    function Get-Failure([string]$message, [string]$hint, [int]$code = 1) {
        $failure = New-Object System.Exception $message
        $failure.Data['hint'] = $hint
        $failure.Data['code'] = $code
        return $failure
    }

    function Invoke-Step([string]$name, [scriptblock]$work) {
        $step = @{ Detail = $null; Skip = $null; Notes = (New-Object System.Collections.ArrayList) }
        $clock = [Diagnostics.Stopwatch]::StartNew()
        Write-Pending $name
        try { $null = & $work $step }
        catch {
            Clear-Pending
            Write-StepLine $name 'fail' $clock.Elapsed $step
            throw
        }
        Clear-Pending
        Write-StepLine $name $(if ($step.Skip) { 'skip' } else { 'ok' }) $clock.Elapsed $step
    }

    # ---- PATH: edits the user value in the registry without expanding it, keeps its kind and other entries ----

    function Get-PathKind($key) {
        $kind = [Microsoft.Win32.RegistryValueKind]::ExpandString
        try { if ($key.GetValueKind('Path') -eq [Microsoft.Win32.RegistryValueKind]::String) { $kind = [Microsoft.Win32.RegistryValueKind]::String } } catch { $kind = [Microsoft.Win32.RegistryValueKind]::ExpandString }
        return $kind
    }

    function Test-PathEntry([string]$entry, [string]$dir) {
        $want = $dir.TrimEnd('\').ToLowerInvariant()
        foreach ($form in @($entry, [Environment]::ExpandEnvironmentVariables($entry))) {
            if ($form.Trim().TrimEnd('\').ToLowerInvariant() -eq $want) { return $true }
        }
        return $false
    }

    # appends $dir to the Path value of $key unless it is already there
    function Add-ToPathValue($key, [string]$dir) {
        $raw = [string]$key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        foreach ($entry in ($raw -split ';')) {
            if ($entry.Trim() -and (Test-PathEntry $entry $dir)) { return 'present' }
        }
        $new = if ($raw.Trim()) { $raw.TrimEnd(';', ' ') + ';' + $dir } else { $dir }
        $key.SetValue('Path', $new, (Get-PathKind $key))
        return 'added'
    }

    # drops every entry that is $dir, leaves the rest as written
    function Clear-FromPathValue($key, [string]$dir) {
        $raw = [string]$key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        $keep = New-Object System.Collections.ArrayList
        $dropped = 0
        foreach ($entry in ($raw -split ';')) {
            if (-not $entry.Trim()) { continue }
            if (Test-PathEntry $entry $dir) { $dropped++ } else { [void]$keep.Add($entry) }
        }
        if ($dropped -eq 0) { return 'absent' }
        $key.SetValue('Path', ($keep -join ';'), (Get-PathKind $key))
        return 'removed'
    }

    function Edit-UserPath([string]$action, [string]$dir) {
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
        try {
            if ($action -eq 'add') { return (Add-ToPathValue $key $dir) }
            return (Clear-FromPathValue $key $dir)
        }
        finally { $key.Close() }
    }

    function Edit-SessionPath([string]$action, [string]$dir) {
        $want = $dir.TrimEnd('\').ToLowerInvariant()
        $parts = @($env:Path -split ';' | Where-Object { $_ })
        $has = @($parts | Where-Object { $_.TrimEnd('\').ToLowerInvariant() -eq $want }).Count -gt 0
        if ($action -eq 'add' -and -not $has) { $env:Path = "$dir;$env:Path" }
        if ($action -eq 'remove' -and $has) { $env:Path = (@($parts | Where-Object { $_.TrimEnd('\').ToLowerInvariant() -ne $want }) -join ';') }
    }

    # tells Explorer and new terminals the user environment changed (WM_SETTINGCHANGE). true when the broadcast went through
    function Send-EnvironmentChange {
        try {
            if (-not ('InstallerNative.Broadcast' -as [type])) {
                Add-Type -Namespace InstallerNative -Name Broadcast -MemberDefinition ('[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)] ' +
                    'public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);')
            }
            $result = [UIntPtr]::Zero
            # HWND_BROADCAST 0xFFFF, WM_SETTINGCHANGE 0x1A, SMTO_ABORTIFHUNG 2, 5 seconds
            $reply = [InstallerNative.Broadcast]::SendMessageTimeout([IntPtr]0xFFFF, 0x1A, [UIntPtr]::Zero, 'Environment', 2, 5000, [ref]$result)
            return $reply -ne [IntPtr]::Zero
        }
        catch { return $false }
    }

    # ---- versions: compared on the numeric core, so 1.10.0 > 1.9.0 and +build or -prerelease do not matter ----

    function Get-VersionCore([string]$version) {
        $core = ($version.TrimStart('v') -split '[+-]')[0]
        return @($core -split '\.' | ForEach-Object { [int]$_ })
    }

    # -1 when $a is older than $b, 1 when newer, 0 when the numeric cores match
    function Compare-Version([string]$a, [string]$b) {
        $x = Get-VersionCore $a
        $y = Get-VersionCore $b
        for ($i = 0; $i -lt 3; $i++) {
            if ($x[$i] -lt $y[$i]) { return -1 }
            if ($x[$i] -gt $y[$i]) { return 1 }
        }
        return 0
    }

    # equal once +build is dropped, a prerelease still counts
    function Test-SameVersion([string]$a, [string]$b) {
        return ($a.TrimStart('v') -split '\+')[0] -eq ($b.TrimStart('v') -split '\+')[0]
    }

    # ---- files: renames, not overwrites. a running exe can be renamed on windows but not overwritten ----

    # <name>.old, or <name>.old.<n> when an older .old is still locked by a running copy
    function Get-AsideName([string]$target) {
        $old = "$target.old"
        if (-not (Test-Path -LiteralPath $old)) { return $old }
        for ($n = 1; ; $n++) {
            if (-not (Test-Path -LiteralPath "$old.$n")) { return "$old.$n" }
        }
    }

    # deletes <name>.old and <name>.old.<n>, exact names only. returns how many are still there (locked)
    function Clear-OldCopy([string]$dir, [string]$name) {
        if (-not (Test-Path -LiteralPath $dir)) { return 0 }
        $pattern = '^' + [regex]::Escape($name) + '\.old(\.[0-9]+)?$'
        $left = 0
        foreach ($file in @(Get-ChildItem -LiteralPath $dir -File -Force | Where-Object { $_.Name -match $pattern })) {
            Remove-Item -LiteralPath $file.FullName -Force -ErrorAction SilentlyContinue
            if (Test-Path -LiteralPath $file.FullName) { $left++ }
        }
        return $left
    }

    # puts the swapped files back. returns the paths it could not restore, so the failure can name them
    function Undo-Swap($swap) {
        $stranded = New-Object System.Collections.ArrayList
        for ($i = $swap.Done.Count - 1; $i -ge 0; $i--) {
            $item = $swap.Done[$i]
            if ($item.Aside) {
                if (Test-Path -LiteralPath $item.Aside) {
                    Move-Item -LiteralPath $item.Aside -Destination $item.Target -Force -ErrorAction SilentlyContinue
                    if (Test-Path -LiteralPath $item.Aside) { [void]$stranded.Add($item.Aside) }
                }
            }
            else {
                Remove-Item -LiteralPath $item.Target -Force -Confirm:$false -ErrorAction SilentlyContinue
                if (Test-Path -LiteralPath $item.Target) { [void]$stranded.Add($item.Target) }
            }
        }
        if ($swap.CreatedDir -and $stranded.Count -eq 0) { Remove-Item -LiteralPath $swap.Dir -Force -Confirm:$false -ErrorAction SilentlyContinue }
        return @($stranded)
    }

    # moves the files of $payload into $dir and returns the swap, so the caller can undo it. any failure here puts every file back
    function Install-Payload([string]$payload, [string]$dir) {
        $swap = @{ Dir = $dir; CreatedDir = (-not (Test-Path -LiteralPath $dir)); Done = (New-Object System.Collections.ArrayList); Names = (New-Object System.Collections.ArrayList) }
        try {
            New-Item -ItemType Directory -Path $dir -Force | Out-Null
            foreach ($file in @(Get-ChildItem -LiteralPath $payload -File)) {
                $target = Join-Path $dir $file.Name
                [void](Clear-OldCopy $dir $file.Name)
                $aside = $null
                if (Test-Path -LiteralPath $target) {
                    $aside = Get-AsideName $target
                    Move-Item -LiteralPath $target -Destination $aside
                }
                # recorded before the move, so a failed move still puts the old file back
                [void]$swap.Done.Add(@{ Target = $target; Aside = $aside })
                [void]$swap.Names.Add($file.Name)
                Move-Item -LiteralPath $file.FullName -Destination $target
            }
        }
        catch {
            $reason = $_.Exception.Message
            $stranded = @(Undo-Swap $swap)
            $outcome = if ($stranded.Count) { 'could not put back: ' + ($stranded -join ', ') } else { 'the old ones were restored' }
            throw (Get-Failure "could not replace the files ($reason), $outcome" 'try: close any running starter and run this again')
        }
        return $swap
    }

    # returns the version (first word of `--version`), or $null when the exe is missing or broken
    function Get-ExeVersion([string]$path) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
        try { $first = (Get-ExeOutput $path) -split '\s+' | Select-Object -First 1 } catch { return $null }
        if ($first -match $versionPattern) { return $first.TrimStart('v') }
        return $null
    }

    function Get-ExeOutput([string]$path) {
        $info = New-Object System.Diagnostics.ProcessStartInfo
        $info.FileName = $path
        $info.Arguments = '--version'
        $info.UseShellExecute = $false
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $info.CreateNoWindow = $true
        $process = [Diagnostics.Process]::Start($info)
        $text = $process.StandardOutput.ReadToEndAsync()
        $errText = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(15000)) { $process.Kill(); throw 'it did not answer within 15 seconds' }
        if ($process.ExitCode -ne 0) { throw ("it exited with code $($process.ExitCode): " + $errText.Result.Trim()) }
        return $text.Result.Trim()
    }

    function Test-DownloadUrl([string]$url) {
        if ($S.Override) {
            $uri = $null
            return [Uri]::TryCreate($url, [UriKind]::Absolute, [ref]$uri) -and $uri.Scheme -eq 'http' -and $uri.IsLoopback
        }
        return $url.StartsWith("https://github.com/$repo/releases/download/")
    }

    function Get-HttpStatus($record) {
        $response = $record.Exception.Response
        if ($response) { return [int]$response.StatusCode }
        return 0
    }

    # ---- the run ----

    $S = @{ Override = $false; Work = $null; Version = $null; Same = $false; Outcome = 'installed'; KeepPath = $false; Reported = $null }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $exitCode = 0
    $footer = $null
    try {
        # args: a param wins over its env var
        if ($unknown.Count) { throw (Get-Failure ("unknown argument '" + ($unknown -join ' ') + "'") 'try: install.ps1 -Version 1.2.3 -InstallDir <dir> -Force -NoPath -Uninstall' 2) }
        $wantVersion = if ($Version) { $Version } else { $env:STARTER_VERSION }
        if ($wantVersion) {
            if ($wantVersion.Trim() -notmatch $versionPattern) { throw (Get-Failure "'$wantVersion' is not a version" 'try: install.ps1 -Version 1.2.3' 2) }
            $wantVersion = $wantVersion.Trim().TrimStart('v')
        }
        $wantForce = if ($null -ne $paramForce) { $paramForce } else { Test-Flag $env:STARTER_FORCE }
        $wantNoPath = if ($null -ne $paramNoPath) { $paramNoPath } else { Test-Flag $env:STARTER_NO_PATH }
        if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
            throw (Get-Failure 'install.ps1 is for Windows' 'try: curl -fsSL https://raw.githubusercontent.com/codywilliamson/starter/main/install.sh | sh')
        }
        $dirText = if ($InstallDir) { $InstallDir } elseif ($env:STARTER_INSTALL_DIR) { $env:STARTER_INSTALL_DIR } else { Join-Path $env:LOCALAPPDATA 'Programs\starter' }
        $installDir = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($dirText))
        # a drive root keeps its backslash: `C:` alone means the current folder on that drive
        if ($installDir -ne [IO.Path]::GetPathRoot($installDir)) { $installDir = $installDir.TrimEnd('\') }
        if (Test-Path -LiteralPath $installDir -PathType Leaf) { throw (Get-Failure "$installDir is a file, not a folder" 'try: install.ps1 -InstallDir <folder>' 2) }
        $exe = Join-Path $installDir $exeName

        $api = "https://api.github.com/repos/$repo/releases"
        $releaseUrl = if ($wantVersion) { "$api/tags/v$wantVersion" } else { "$api/latest" }
        $source = "github.com/$repo"
        if ($env:STARTER_RELEASES_URL) {
            $releaseUrl = $env:STARTER_RELEASES_URL
            $parsed = $null
            if (-not ([Uri]::TryCreate($releaseUrl, [UriKind]::Absolute, [ref]$parsed) -and $parsed.Scheme -eq 'http' -and $parsed.IsLoopback)) {
                throw (Get-Failure 'STARTER_RELEASES_URL must be plain http to a loopback address' 'try: remove STARTER_RELEASES_URL to install from GitHub' 2)
            }
            $S.Override = $true
            $source = $parsed.Authority
        }

        $facts = @(, @('target', $installDir))
        if (-not $Uninstall) { $facts = @(, @('version', $(if ($wantVersion) { $wantVersion } else { 'latest' }))) + $facts + @(, @('source', $source)) }
        Write-Title "$verb starter" $facts

        if ($Uninstall) {
            Invoke-Step 'remove' {
                param($step)
                if (-not (Test-Path -LiteralPath $installDir)) { $step.Skip = 'not installed'; return }
                $removed = 0
                $stuck = New-Object System.Collections.ArrayList
                foreach ($name in $shippedNames) {
                    $file = Join-Path $installDir $name
                    if (Test-Path -LiteralPath $file) {
                        Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
                        if (Test-Path -LiteralPath $file) {
                            # a running exe cannot be deleted but can be renamed out of the way
                            $aside = Get-AsideName $file
                            Move-Item -LiteralPath $file -Destination $aside -ErrorAction SilentlyContinue
                            if (-not (Test-Path -LiteralPath $file)) { $removed++ } else { [void]$stuck.Add($name) }
                        }
                        else { $removed++ }
                    }
                    $left = Clear-OldCopy $installDir $name
                    if ($left -gt 0) { [void]$stuck.Add("$name.old") }
                }
                $folder = 'folder kept'
                $rest = @(Get-ChildItem -LiteralPath $installDir -Force)
                if ($rest.Count -eq 0) {
                    Remove-Item -LiteralPath $installDir -Force -Confirm:$false -ErrorAction SilentlyContinue
                    $folder = 'folder removed'
                }
                elseif (@($rest | Where-Object { $_.Name -notmatch '^(starter\.exe|starter\.pdb)(\.old(\.[0-9]+)?)?$' }).Count -gt 0) {
                    $S.KeepPath = $true
                    if ($removed -gt 0) { [void]$step.Notes.Add("$installDir has other files in it, so the folder was left") }
                }
                foreach ($name in $stuck) { [void]$step.Notes.Add("$name is in use, close starter and delete it, or it goes on the next uninstall") }
                if ($removed -eq 0 -and $folder -eq 'folder kept') { $step.Skip = 'not installed'; return }
                $step.Detail = "$removed " + $(if ($removed -eq 1) { 'file' } else { 'files' }) + ", $folder"
                $S.Outcome = 'uninstalled'
            }
            Invoke-Step 'path' {
                param($step)
                # a folder that stays still has to be reachable, so it stays on PATH
                if ($S.KeepPath) { $step.Skip = 'folder still has other files'; return }
                if ($wantNoPath) { $step.Skip = '-NoPath'; return }
                $result = Edit-UserPath 'remove' $installDir
                Edit-SessionPath 'remove' $installDir
                if ($result -eq 'removed' -and -not (Send-EnvironmentChange)) { [void]$step.Notes.Add('could not tell other programs about the change, open a new terminal') }
                $step.Detail = if ($result -eq 'removed') { 'removed from your user PATH' } else { 'not on your user PATH' }
            }
            $headline = if ($S.Outcome -eq 'uninstalled') { 'uninstalled starter' } else { 'starter was not installed' }
            Write-Finish $headline $clock.Elapsed @()
            $footer = if ($S.Outcome -eq 'uninstalled') { "starter removed from $installDir" } else { "starter not installed in $installDir" }
        }
        else {
            $installed = Get-ExeVersion $exe

            Invoke-Step 'resolve' {
                param($step)
                $arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
                if ($arch -eq 'ARM64') { [void]$step.Notes.Add('windows on ARM: installing the x64 build, which runs under emulation') }
                elseif ($arch -ne 'AMD64') { throw (Get-Failure "starter only ships a win-x64 build and this machine is $arch" "try: see the builds at $releasesPage") }

                $headers = @{ 'User-Agent' = 'starter-install'; 'Accept' = 'application/vnd.github+json' }
                # the token goes to the api host only, never to a download. 5.1 would forward it on a redirect to another host, 7+ strips it
                if ($env:GITHUB_TOKEN -and $PSVersionTable.PSVersion.Major -ge 7 -and $releaseUrl.StartsWith('https://api.github.com/')) { $headers['Authorization'] = "Bearer $($env:GITHUB_TOKEN)" }
                try { $release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers -UseBasicParsing }
                catch {
                    $status = Get-HttpStatus $_
                    if ($status -eq 403 -or $status -eq 429) {
                        throw (Get-Failure "GitHub refused the request (HTTP $status), most likely its rate limit of 60 unauthenticated requests an hour per IP" 'try: wait a few minutes and run this again, or set GITHUB_TOKEN')
                    }
                    if ($status -eq 404) { throw (Get-Failure $(if ($wantVersion) { "there is no release v$wantVersion" } else { 'there is no release yet' }) "try: see the versions at $releasesPage") }
                    throw (Get-Failure ('could not read the release: ' + $_.Exception.Message) "try: check your connection and run this again, or see $releasesPage")
                }
                if ($release -is [string]) { $release = $release | ConvertFrom-Json }
                if (-not $release.tag_name -or ([string]$release.tag_name).Trim() -notmatch $versionPattern) { throw (Get-Failure 'the release has no usable tag' "try: see $releasesPage") }
                $S.Version = ([string]$release.tag_name).Trim().TrimStart('v')
                $S.Archive = "starter-$($S.Version)-win-x64.zip"
                $archiveAsset = @($release.assets | Where-Object { $_.name -eq $S.Archive })[0]
                $sumAsset = @($release.assets | Where-Object { $_.name -eq "$($S.Archive).sha256" })[0]
                if (-not $archiveAsset -or -not $sumAsset) { throw (Get-Failure "release v$($S.Version) has no $($S.Archive) and $($S.Archive).sha256" "try: see $releasesPage") }
                foreach ($asset in @($archiveAsset, $sumAsset)) {
                    if (-not (Test-DownloadUrl ([string]$asset.browser_download_url))) { throw (Get-Failure "unexpected download url $($asset.browser_download_url)" "try: see $releasesPage") }
                }
                $S.ArchiveUrl = [string]$archiveAsset.browser_download_url
                $S.SumUrl = [string]$sumAsset.browser_download_url
                $S.Same = [bool]$installed -and (Test-SameVersion $installed $S.Version) -and -not $wantForce
                $step.Detail = "starter $($S.Version)"
            }

            Invoke-Step 'download' {
                param($step)
                if ($S.Same) { $step.Skip = 'already installed'; return }
                $S.Work = Join-Path ([IO.Path]::GetTempPath()) ('starter-install-' + [Guid]::NewGuid().ToString('N'))
                New-Item -ItemType Directory -Path $S.Work | Out-Null
                $S.Zip = Join-Path $S.Work $S.Archive
                $S.SumFile = $S.Zip + '.sha256'
                try {
                    # no token here: these hosts are not the api
                    Invoke-WebRequest -Uri $S.ArchiveUrl -OutFile $S.Zip -Headers @{ 'User-Agent' = 'starter-install' } -UseBasicParsing
                    Invoke-WebRequest -Uri $S.SumUrl -OutFile $S.SumFile -Headers @{ 'User-Agent' = 'starter-install' } -UseBasicParsing
                }
                catch { throw (Get-Failure ('download failed: ' + $_.Exception.Message) "try: run this again, or download by hand from $releasesPage") }
                $step.Detail = "$($S.Archive), " + (Format-Size (Get-Item -LiteralPath $S.Zip).Length)
            }

            Invoke-Step 'verify' {
                param($step)
                if ($S.Same) { $step.Skip = 'already installed'; return }
                $expected = ([IO.File]::ReadAllText($S.SumFile).Trim() -split '\s+')[0].ToLowerInvariant()
                if ($expected -notmatch '^[0-9a-f]{64}$') { throw (Get-Failure 'the .sha256 file is malformed, nothing was installed' "try: see $releasesPage") }
                # not Get-FileHash: on 5.1 it lives in a script module that fails to load when PSModulePath comes from pwsh 7
                $sha = [Security.Cryptography.SHA256]::Create()
                $stream = [IO.File]::OpenRead($S.Zip)
                try { $actual = -join ($sha.ComputeHash($stream) | ForEach-Object { $_.ToString('x2') }) }
                finally { $stream.Dispose(); $sha.Dispose() }
                if ($actual -ne $expected) { throw (Get-Failure "sha256 mismatch (expected $expected, got $actual), nothing was installed" "try: run this again, or see $releasesPage") }
                $step.Detail = 'sha256 ok'
            }

            Invoke-Step 'install' {
                param($step)
                $locked = 0
                foreach ($name in $shippedNames) { $locked += Clear-OldCopy $installDir $name }
                if ($S.Same) {
                    $step.Detail = "already installed, starter $($S.Version)"
                    $S.Outcome = 'unchanged'
                }
                else {
                    $stage = Join-Path $S.Work 'x'
                    # not Expand-Archive: modules like Pscx shadow it with a different signature
                    Add-Type -AssemblyName System.IO.Compression.FileSystem
                    [IO.Compression.ZipFile]::ExtractToDirectory($S.Zip, $stage)
                    $payload = $stage
                    $folder = Get-ChildItem -LiteralPath $stage -Directory | Select-Object -First 1
                    if (-not (Test-Path -LiteralPath (Join-Path $stage $exeName)) -and $folder) { $payload = $folder.FullName }
                    if (-not (Test-Path -LiteralPath (Join-Path $payload $exeName))) { throw (Get-Failure "the archive has no $exeName, nothing was installed" "try: see $releasesPage") }
                    $swap = Install-Payload $payload $installDir
                    # run the new exe before anything else is touched: a build that cannot start must not cost the user a working one
                    try { $S.Reported = Get-ExeOutput $exe }
                    catch {
                        $why = $_.Exception.Message
                        $hadOld = @($swap.Done | Where-Object { $_.Aside }).Count -gt 0
                        $stranded = @(Undo-Swap $swap)
                        $outcome = if ($stranded.Count) { 'could not put back: ' + ($stranded -join ', ') } elseif ($hadOld) { 'the old one was restored' } else { 'nothing was installed' }
                        throw (Get-Failure "the new exe did not run, $outcome ($why)" "try: run this again, or see $releasesPage")
                    }
                    foreach ($name in $swap.Names) { $locked += Clear-OldCopy $installDir $name }
                    if ($installed -and (Test-SameVersion $installed $S.Version)) { $S.Outcome = 'reinstalled'; $step.Detail = "reinstalled $($S.Version)" }
                    elseif ($installed) {
                        $S.Outcome = if ((Compare-Version $S.Version $installed) -lt 0) { 'downgraded' } else { 'updated' }
                        $step.Detail = "$installed -> $($S.Version)"
                    }
                    else { $S.Outcome = 'installed'; $step.Detail = "starter $($S.Version)" }
                }
                if ($locked -gt 0) { [void]$step.Notes.Add('an old copy is still in use, the next run removes it') }
            }

            Invoke-Step 'path' {
                param($step)
                if ($wantNoPath) { $step.Skip = '-NoPath'; return }
                try { $result = Edit-UserPath 'add' $installDir }
                catch { throw (Get-Failure ('could not edit your user PATH: ' + $_.Exception.Message) 'try: run this again with -NoPath and add the folder yourself') }
                Edit-SessionPath 'add' $installDir
                if ($result -eq 'added') {
                    $step.Detail = 'added to your user PATH'
                    if (Send-EnvironmentChange) { [void]$step.Notes.Add('new terminals pick it up') }
                    else { [void]$step.Notes.Add('could not tell other programs about the change, open a new terminal') }
                }
                else { $step.Detail = 'already on your user PATH' }
            }

            Invoke-Step 'check' {
                param($step)
                $reported = $S.Reported
                if (-not $reported) {
                    try { $reported = Get-ExeOutput $exe }
                    catch { throw (Get-Failure "$exe does not run: $($_.Exception.Message)" 'try: run this again with -Force') }
                }
                $step.Detail = $reported
                if (-not (Test-SameVersion ($reported -split '\s+')[0] $S.Version)) { [void]$step.Notes.Add("the release is v$($S.Version) but the exe reports $reported") }
            }

            $headline = switch ($S.Outcome) {
                'unchanged' { "already installed, starter $($S.Version)" }
                'updated' { "updated starter $installed to $($S.Version)" }
                'downgraded' { "downgraded starter $installed to $($S.Version)" }
                'reinstalled' { "reinstalled starter $($S.Version)" }
                default { "installed starter $($S.Version)" }
            }
            $run = if ($wantNoPath) { "& '$exe'" } else { 'starter' }
            Write-Finish $headline $clock.Elapsed @("try: $run --help", "try: $run update --check")
            $footer = "starter $($S.Version) -> $installDir"
        }
    }
    catch {
        $failure = $_.Exception
        $exitCode = if ($failure.Data['code']) { [int]$failure.Data['code'] } else { 1 }
        Write-Failure $failure.Message ([string]$failure.Data['hint'])
        $footer = $null
    }
    finally {
        if ($S.Work) { Remove-Item -LiteralPath $S.Work -Recurse -Force -ErrorAction SilentlyContinue }
    }
    if ($mode -eq 'agent' -and $footer) { Write-Err ("${verb}: " + (Get-Clean $footer) + ', ' + (Format-Duration $clock.Elapsed)) }
    $global:LASTEXITCODE = $exitCode
    # under iex or a scriptblock, `exit` would close the user's shell, so only a run of this very file exits
    if ($exitCode -ne 0 -and $OwnFile) { exit $exitCode }
} $args ($MyInvocation.MyCommand.CommandType -eq 'ExternalScript' -and $MyInvocation.MyCommand.ScriptBlock.ToString().Contains('own-file-marker-7f3a'))
