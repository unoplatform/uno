<#
.SYNOPSIS
    Checks that every package group in src/Uno.Sdk/packages.json names the MSBuild property
    that overrides its version, and that this matches what the Uno.Sdk code actually does.

.DESCRIPTION
    Contract: "versionProperty" names the MSBuild property that overrides the group's version; none
    means no property (only Core); one property may feed several groups (MauiVersion). Outside tools
    (uno.templates' Uno.Sdk.Updater, the canary NuGet updater) read the packed
    targets/netstandard2.0/packages.json and map a property to its group's first package, so package
    order matters and renaming or removing a property or the field breaks them. Keep the field after
    "version": Uno.Sdk.AddInVersionValidation.Tests.csproj needs "group" and "version" adjacent.

    The pairing itself lives in code, so this script keeps the two in sync. It fails when:
      - a group's "versionProperty" key isn't spelled with that exact case, or its value isn't a
        non-empty string;
      - a property is passed to the <ImplicitPackagesResolver_v0> element of
        Uno.Implicit.Packages.targets but no UpdateManifest(PackageManifest.Group.X, Property) call
        uses it, or the reverse (commented-out calls don't count);
      - an UpdateManifest call can't be read (named arguments are accepted), with its line;
      - an UpdateManifest(Group.X, Property) call has no matching "versionProperty" on group X, or a
        group's "versionProperty" matches no call;
      - a group other than Core has neither a "versionProperty" nor an UpdateManifest call;
      - a property is missing from Sdk.props.buildschema.json (IDE completion) or has no row in the
        "Implicit Packages" tables of doc/articles/features/using-the-uno-sdk.md;
      - those tables list a property that isn't an Uno.Sdk property anymore, or link a property to
        a package it doesn't control.

    Run with pwsh 7.1+. No network access; runs on every branch.

.PARAMETER RepoRoot
    Repository root. Defaults to three levels above this script's folder.
#>

#Requires -Version 7.1
param(
    [string]$RepoRoot
)

$ErrorActionPreference = 'Stop'

if (-not $RepoRoot) {
    $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..' '..' '..')).Path
}

# Only these groups may have neither a "versionProperty" nor an UpdateManifest call (the SDK refuses
# to override Core), so a new group can't be added without deciding its property.
$groupsWithoutProperty = @('Core')

function Stop-Validation([string[]]$Messages) {
    Write-Host "Uno.Sdk version properties are out of sync ($($Messages.Count)):" -ForegroundColor Red
    foreach ($message in $Messages) {
        Write-Host "  - $message" -ForegroundColor Red
        if ($env:TF_BUILD) { Write-Host "##vso[task.logissue type=error]$message" }
    }
    exit 1
}

# Blanks out // and /* */ comments but keeps their line breaks, so offsets and line numbers stay
# right. String and char literals are matched first so "https://..." or "dir/*" isn't a comment.
function Remove-CSharpComments([string]$Text) {
    $pattern = '@"(?:""|[^"])*"|"(?:\\.|[^"\\\n])*"|''(?:\\.|[^''\\\n])*''|//[^\n]*|/\*.*?\*/'
    [regex]::Replace($Text, $pattern, {
            param($m)
            if ($m.Value[0] -eq '/') { [regex]::Replace($m.Value, '[^\n]', ' ') } else { $m.Value }
        }, 'Singleline')
}

$resolverPath = Join-Path $RepoRoot 'src/Uno.Sdk/Tasks/ImplicitPackagesResolver.cs'
$targetsPath = Join-Path $RepoRoot 'src/Uno.Sdk/targets/Uno.Implicit.Packages.targets'
$manifestPath = Join-Path $RepoRoot 'src/Uno.Sdk/packages.json'
$schemaPath = Join-Path $RepoRoot 'src/Uno.Sdk/Sdk/Sdk.props.buildschema.json'
$docPath = Join-Path $RepoRoot 'doc/articles/features/using-the-uno-sdk.md'

$missing = @($resolverPath, $targetsPath, $manifestPath, $schemaPath, $docPath) |
    Where-Object { -not (Test-Path $_ -PathType Leaf) } |
    ForEach-Object { "File not found: $_" }
if ($missing) {
    Stop-Validation $missing
}

$errors = [System.Collections.Generic.List[string]]::new()

# 1. Group -> property pairs from the code. A property may feed several groups
#    (MauiVersion moves both Maui and MauiCompatibility). Named arguments and a missing
#    "PackageManifest." prefix are accepted.
$resolverText = Get-Content $resolverPath -Raw
$resolver = Remove-CSharpComments $resolverText
$pairPattern = '\bUpdateManifest\(\s*(?:groupName\s*:\s*)?(?:PackageManifest\.)?Group\.(\w+)\s*,\s*(?:version\s*:\s*)?(\w+)\s*\)'
$pairMatches = [regex]::Matches($resolver, $pairPattern)
$pairs = @($pairMatches | ForEach-Object { [pscustomobject]@{ Group = $_.Groups[1].Value; Property = $_.Groups[2].Value } })

if ($pairs.Count -eq 0) {
    Stop-Validation "No UpdateManifest(PackageManifest.Group.X, Property) calls found in $resolverPath. Update this script if the code changed shape."
}

# Fail closed: every UpdateManifest call must be one this script can read, so a call written
# another way (an expression instead of a property, a variable group name...) is reported
# instead of being skipped.
$readable = @($pairMatches | ForEach-Object { $_.Index })
foreach ($call in [regex]::Matches($resolver, '\bUpdateManifest\(')) {
    if ($call.Index -notin $readable) {
        $line = ($resolverText.Substring(0, $call.Index) -split "`n").Count
        $text = ($resolverText.Substring($call.Index) -split "`n")[0].Trim()
        $errors.Add("ImplicitPackagesResolver.cs line ${line}: this script can't read '$text'. Use UpdateManifest(PackageManifest.Group.X, XxxVersion), or update the script.")
    }
}

$codeProperties = @($pairs.Property | Sort-Object -Unique)

# 2. Properties the targets pass to the resolver task: the XxxVersion="$(XxxVersion)" attributes of
#    the <ImplicitPackagesResolver_v0> element only, in either quote style, outside XML comments.
$targets = [regex]::Replace((Get-Content $targetsPath -Raw), '<!--.*?-->', '', 'Singleline')
$taskElements = [regex]::Matches($targets, '<ImplicitPackagesResolver_v0\b(?:\s+[\w.:-]+\s*=\s*(?:"[^"]*"|''[^'']*''))*\s*/?>')
if ($taskElements.Count -eq 0) {
    $errors.Add("No <ImplicitPackagesResolver_v0 ...> element found in Uno.Implicit.Packages.targets. Update this script if the targets changed shape.")
    Stop-Validation $errors
}
$targetProperties = @($taskElements |
    ForEach-Object { [regex]::Matches($_.Value, '\b(\w+Version)\s*=\s*(["''])\$\(\1\)\2') } |
    ForEach-Object { $_.Groups[1].Value } |
    Sort-Object -Unique)

foreach ($property in $targetProperties) {
    if ($property -notin $codeProperties) {
        $errors.Add("$property is passed to ImplicitPackagesResolver in Uno.Implicit.Packages.targets, but no UpdateManifest(PackageManifest.Group.X, $property) call uses it.")
    }
}
foreach ($property in $codeProperties) {
    if ($property -notin $targetProperties) {
        $errors.Add("$property is used in an UpdateManifest call, but Uno.Implicit.Packages.targets doesn't pass it to ImplicitPackagesResolver.")
    }
}

# 3. Each pair must be recorded on its group in packages.json, and nothing else may be. The outside
#    tools read the key with its exact case and expect a string, so a "VersionProperty" key or a
#    non-string value is reported as such rather than as a missing field.
try {
    $groups = @(Get-Content $manifestPath -Raw | ConvertFrom-Json)
}
catch {
    $errors.Add("src/Uno.Sdk/packages.json can't be read: $($_.Exception.Message)")
    Stop-Validation $errors
}

$declared = @{}
$invalidField = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($group in $groups) {
    foreach ($key in @($group.PSObject.Properties | Where-Object { $_.Name -ieq 'versionProperty' })) {
        if ($key.Name -cne 'versionProperty') {
            $errors.Add("packages.json group '$($group.group)' has a ""$($key.Name)"" key. Write ""versionProperty"": the tools that read it match the exact case.")
            [void]$invalidField.Add($group.group)
        }
        elseif ($key.Value -isnot [string] -or -not $key.Value.Trim()) {
            $errors.Add("packages.json group '$($group.group)' has ""versionProperty"": $(ConvertTo-Json $key.Value -Compress); it must be the property name as a non-empty string.")
            [void]$invalidField.Add($group.group)
        }
        else {
            $declared[$group.group] = $key.Value
        }
    }
}

foreach ($pair in $pairs) {
    $group = $groups | Where-Object { $_.group -ieq $pair.Group } | Select-Object -First 1
    if (-not $group) {
        $errors.Add("UpdateManifest(PackageManifest.Group.$($pair.Group), $($pair.Property)): packages.json has no group named '$($pair.Group)'.")
        continue
    }
    if ($invalidField.Contains($group.group)) {
        continue
    }

    $property = $declared[$group.group]
    if (-not $property) {
        $errors.Add("packages.json group '$($group.group)' has no ""versionProperty"". Add ""versionProperty"": ""$($pair.Property)"" after its ""version"".")
    }
    elseif ($property -cne $pair.Property) {
        $errors.Add("packages.json group '$($group.group)' has ""versionProperty"": ""$property"", but the code overrides it with $($pair.Property).")
    }
}

foreach ($group in $groups) {
    if ($invalidField.Contains($group.group) -or ($pairs | Where-Object { $_.Group -ieq $group.group })) {
        continue
    }

    if ($declared.ContainsKey($group.group)) {
        $errors.Add("packages.json group '$($group.group)' has ""versionProperty"": ""$($declared[$group.group])"", but no UpdateManifest(PackageManifest.Group.$($group.group), $($declared[$group.group])) call exists.")
    }
    elseif ($group.group -notin $groupsWithoutProperty) {
        $errors.Add("packages.json group '$($group.group)' has no ""versionProperty"" and no UpdateManifest call, so no property overrides its version. Add an XxxVersion property (see .claude/rules/build-system.md), or add the group to `$groupsWithoutProperty in this script.")
    }
}

# 4. Every property is described for IDE completion.
$schema = Get-Content $schemaPath -Raw
foreach ($property in $codeProperties) {
    if ($schema -notmatch ('"' + [regex]::Escape($property) + '"\s*:')) {
        $errors.Add("$property is missing from src/Uno.Sdk/Sdk/Sdk.props.buildschema.json (IDE completion for the Uno.Sdk properties).")
    }
}

# 5. The "Implicit Packages" tables of the docs list exactly the current properties, each linking
#    only packages it controls. A mention elsewhere on the page (a note, a sample) isn't a row.
$doc = Get-Content $docPath -Raw
$docName = 'doc/articles/features/using-the-uno-sdk.md'
$rowCount = 0
$section = [regex]::Match($doc, '(?ms)^## Implicit Packages\s*$(.*?)^## Using Central Package Management')
if (-not $section.Success) {
    $errors.Add("${docName}: the '## Implicit Packages' section (up to '## Using Central Package Management') was not found. Update this script if the page was reorganized.")
}
else {
    $rows = [regex]::Matches($section.Groups[1].Value, '(?m)^\|\s*`(\w+Version)`\s*\|([^|]*)\|')
    $rowCount = $rows.Count
    if ($rowCount -eq 0) {
        $errors.Add("${docName}: no | ``XxxVersion`` | ... | rows found in 'Implicit Packages'. Update this script if the tables changed format.")
    }
    else {
        $packagesByProperty = @{}
        foreach ($pair in $pairs) {
            $group = $groups | Where-Object { $_.group -ieq $pair.Group } | Select-Object -First 1
            if (-not $group) {
                continue
            }
            if (-not $packagesByProperty.ContainsKey($pair.Property)) {
                $packagesByProperty[$pair.Property] = [System.Collections.Generic.List[string]]::new()
            }
            $group.packages | ForEach-Object { $packagesByProperty[$pair.Property].Add($_) }
        }

        $documented = @($rows | ForEach-Object { $_.Groups[1].Value })
        foreach ($property in $codeProperties) {
            if ($property -notin $documented) {
                $errors.Add("$property has no row in the 'Implicit Packages' tables of $docName.")
            }
        }

        foreach ($row in $rows) {
            $property = $row.Groups[1].Value
            $cell = $row.Groups[2].Value

            if (-not $packagesByProperty.ContainsKey($property)) {
                $errors.Add("$docName lists $property in 'Implicit Packages', but it isn't an Uno.Sdk version property (removed or renamed?).")
                continue
            }

            # Every package link (nuget.org/packages/<id>) and search link (nuget.org/packages?q=<prefix>)
            # must point to a package the property controls.
            $packages = $packagesByProperty[$property]
            $wrong = @(
                [regex]::Matches($cell, 'nuget\.org/packages/([A-Za-z0-9_.\-]+)') |
                    ForEach-Object { $_.Groups[1].Value } |
                    Where-Object { $_ -notin $packages }
                [regex]::Matches($cell, 'nuget\.org/packages\?q=([A-Za-z0-9_.\-]+)') |
                    ForEach-Object { $_.Groups[1].Value } |
                    Where-Object { $prefix = $_; -not ($packages | Where-Object { $_ -like "$prefix*" }) }
            )
            if ($wrong.Count -gt 0) {
                $errors.Add("${docName}: the $property row links to $($wrong -join ', '), but the property controls $($packages -join ', ').")
            }
        }
    }
}

if ($errors.Count -gt 0) {
    Stop-Validation $errors
}

Write-Host "Uno.Sdk version properties are in sync: $($pairs.Count) group/property pairs, $($codeProperties.Count) properties, $rowCount documented rows." -ForegroundColor Green
