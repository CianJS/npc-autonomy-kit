# PowerShell 7. Offline check of the relief CPU mapping in tools/Start-AdaptiveModel.ps1.
# The launcher is only parsed, never run. All CPU-set records are synthetic.
$ErrorActionPreference = 'Stop'
$tokens = $errors = $null
$launcher = (Resolve-Path -LiteralPath "$PSScriptRoot/../tools/Start-AdaptiveModel.ps1").ProviderPath
$ast = [Management.Automation.Language.Parser]::ParseFile($launcher, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw "Launcher has parse errors: $($errors[0].Message)" }
$source = @($ast.FindAll({ param($node) $node -is [Management.Automation.Language.StringConstantExpressionAst] -and
    $node.StringConstantType -eq 'SingleQuotedHereString' }, $true))
if ($source.Count -ne 1 -or !$source[0].Value.Contains('class NpcReliefPlacement')) { throw 'Expected exactly one C# literal in the launcher.' }
Add-Type -TypeDefinition $source[0].Value

# Each row is logical processor, core, LLC.
function New-Cpus($Rows) {
    $cpus = [Collections.Generic.List[hashtable]]::new()
    foreach ($row in $Rows) {
        $cpus.Add(@{Id=256 + $cpus.Count; Group=0; Logical=$row[0]; Core=$row[1]; Llc=$row[2]; Numa=0; Efficiency=0; Flags=0})
    }
    ,$cpus
}
function Get-Info($Cpus) {
    [byte[]]$info = foreach ($cpu in $Cpus) {
        32, 0, 0, 0, 0, 0, 0, 0; [BitConverter]::GetBytes([uint]$cpu.Id); [BitConverter]::GetBytes([uint16]$cpu.Group)
        $cpu.Logical, $cpu.Core, $cpu.Llc, $cpu.Numa, $cpu.Efficiency, $cpu.Flags; [byte[]]::new(12)
    }
    ,$info
}
function Get-Mask($Cpus) { [long]$mask = 0; foreach ($cpu in $Cpus) { $mask = $mask -bor (1L -shl $cpu.Logical) }; $mask }
$script:cases = 0
$failures = [Collections.Generic.List[string]]::new()
function Check([string]$Name, [long]$Expected, [byte[]]$Info, [long]$Inherited, [int]$Threads = 1) {
    $script:cases++
    $actual = [NpcReliefPlacement]::Map($Info, $Inherited, $Threads)
    if ($actual -ne $Expected) { $failures.Add(('{0}: expected 0x{1:X}, got 0x{2:X}' -f $Name, $Expected, $actual)) }
}

# 24 logical, 12 physical, two equal LLCs.
$rows24 = 0..23 | ForEach-Object { ,@($_, ($_ -band -2), ($_ -lt 12 ? 0 : 12)) }
$good = Get-Info (New-Cpus $rows24)
foreach ($threads in 1, 6) { Check "24 logical, $threads threads" 0xFFF000 $good 0xFFFFFF $threads }
foreach ($threads in -1, 0, 7) { Check "24 logical, $threads threads" 0 $good 0xFFFFFF $threads }
# Second LLC listed first, with scattered logical, core and LLC numbers.
$mixed = New-Cpus @((40,50,3), (5,2,7), (7,4,3), (20,9,7), (3,50,3), (9,2,7), (30,4,3), (1,9,7))
Check 'noncontiguous SMT' 0x10040000088 (Get-Info $mixed) (Get-Mask $mixed) 2
$noSmt = New-Cpus (0..7 | ForEach-Object { ,@($_, $_, ($_ -shr 2)) })
Check 'no SMT' 0xF0 (Get-Info $noSmt) 0xFF 4
$full = New-Cpus (0..63 | ForEach-Object { ,@($_, ($_ -shr 1), ($_ -shr 5)) })
Check '64 logical, signed mask' (-1L -shl 32) (Get-Info $full) -1 16
Check 'only bit 63' ([long]::MinValue) (Get-Info (New-Cpus @((0,0,0), (63,1,1)))) ([long]::MinValue -bor 1L)

# Each change breaks one rule. The inherited mask still matches the records.
$unsafe = [ordered]@{
    'single LLC' = { param($c) foreach ($cpu in $c) { $cpu.Llc = 0 } }
    'three LLCs' = { param($c) foreach ($i in 20..23) { $c[$i].Llc = 20 } }
    'unequal LLCs' = { param($c) $c[12].Llc = $c[13].Llc = 0 }
    'core split across LLCs' = { param($c) $c[12].Llc = 0 }
    'unequal SMT' = { param($c) $c.RemoveAt(23) }
    'mixed efficiency' = { param($c) $c[23].Efficiency = 1 }
    'two NUMA nodes' = { param($c) foreach ($i in 12..23) { $c[$i].Numa = 1 } }
    'two groups' = { param($c) foreach ($i in 12..23) { $c[$i].Group = 1 } }
    'only group 1' = { param($c) foreach ($cpu in $c) { $cpu.Group = 1 } }
    'logical above 63' = { param($c) $c[23].Logical = 87 }
    'duplicate logical' = { param($c) $copy = $c[23].Clone(); $copy.Id = 999; $c.Add($copy) }
    'duplicate id' = { param($c) $c[23].Id = $c[22].Id }
}
# Parked, allocated, allocated to this process, realtime, then unknown bits.
foreach ($bit in 0..7) { $unsafe["flag bit $bit"] = { param($c) $c[5].Flags = 1 -shl $bit }.GetNewClosure() }
foreach ($name in $unsafe.Keys) { $cpus = New-Cpus $rows24; & $unsafe[$name] $cpus; Check $name 0 (Get-Info $cpus) (Get-Mask $cpus) }
foreach ($mask in 0, 0xFFF, 0xFFF000, 0x7FFFFF, 0x1FFFFFF) { Check ('inherited 0x{0:X}' -f $mask) 0 $good $mask }

Check 'null' 0 $null 0
Check 'empty' 0 ([byte[]]::new(0)) 0
foreach ($length in 1, 31, 736, 767) { Check "truncated to $length bytes" 0 $good[0..($length - 1)] 0xFFFFFF }
foreach ($size in -1, 0, 31, 33, 64) { $bad = $good.Clone(); [BitConverter]::GetBytes([int]$size).CopyTo($bad, 736); Check "last record size $size" 0 $bad 0xFFFFFF }
$bad = $good.Clone(); $bad[740] = 1; Check 'unknown record type' 0 $bad 0xFFFFFF

if ($failures.Count) { throw "PLACEMENT_FAIL $($failures.Count)/$cases`n$($failures -join "`n")" }
Write-Output "PLACEMENT_PASS cases=$cases"
