#requires -Version 5.1
<#
.SYNOPSIS
    Offline checks for Diplomacy.CoopCompat.dll against the real game, Coop and Diplomacy DLLs. Starts no game and only
    reads them. Run it twice, because a PC and the server load different builds of Diplomacy: in Windows PowerShell 5.1 for
    a PC (.NET Framework, like the game) and in PowerShell 7 for the server (.NET, names only).
    - Every name the module uses is in this Diplomacy (and MCM), so the server's start would not be refused.
    - Harmony takes every patch on the real methods, the settings travel without loss, and a pact can be made.
    - Coop's session state can be read, and no session runs outside a game.
.PARAMETER CoopBin
    The bin folder of a Coop build with Coop.Api.dll.
.PARAMETER GameFolder
    A Bannerlord of the version in DiplomacyVersion.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$CompatDll,
    [Parameter(Mandatory = $true)][string]$CoopBin,
    [Parameter(Mandatory = $true)][string]$GameFolder,
    [string]$Workshop = 'C:\Program Files (x86)\Steam\steamapps\workshop\content\261550',
    [string]$DiplomacyVersion = '1.5.7'
)

$ErrorActionPreference = 'Stop'
$script:failures = 0
function Assert-True([bool]$Condition, [string]$Name) {
    if ($Condition) { Write-Host "PASS  $Name" } else { Write-Host "FAIL  $Name"; $script:failures++ }
}

$bin = 'bin\Win64_Shipping_Client'
$server = $PSVersionTable.PSEdition -eq 'Core'
$modBin = if ($server) { 'bin\Gaming.Desktop.x64_Shipping_Client' } else { $bin }
# The mods come from Steam Workshop when subscribed, or from the game's own Modules folder when installed there by hand.
function First-File([string[]]$Candidates) { $Candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1 }
$folders = @((Join-Path $GameFolder $bin), (Join-Path $GameFolder "Modules\SandBox\$bin"), (Join-Path $GameFolder "Modules\StoryMode\$bin"),
    (Join-Path $GameFolder "Modules\Native\$bin"), $CoopBin, (Join-Path $Workshop "2881380744\$modBin"), (Join-Path $Workshop "2859232415\$modBin"),
    (Join-Path $Workshop "2859222409\$modBin"), (Join-Path $Workshop "2859238197\$bin"),
    (Join-Path $GameFolder "Modules\Bannerlord.Diplomacy\$modBin"), (Join-Path $GameFolder "Modules\Bannerlord.Diplomacy\bin\Win64_Shipping_Server"),
    (Join-Path $GameFolder "Modules\Bannerlord.ButterLib\$modBin"), (Join-Path $GameFolder "Modules\Bannerlord.UIExtenderEx\$modBin"),
    (Join-Path $GameFolder "Modules\Bannerlord.MBOptionScreen\$bin"))
$diplomacyDll = First-File @((Join-Path $Workshop "2881380744\$modBin\Bannerlord.Diplomacy.$DiplomacyVersion.dll"),
    (Join-Path $GameFolder "Modules\Bannerlord.Diplomacy\$modBin\Bannerlord.Diplomacy.$DiplomacyVersion.dll"),
    (Join-Path $GameFolder "Modules\Bannerlord.Diplomacy\bin\Win64_Shipping_Server\Bannerlord.Diplomacy.$DiplomacyVersion.dll"),
    (Join-Path $GameFolder "Modules\Bannerlord.Diplomacy\$bin\Bannerlord.Diplomacy.$DiplomacyVersion.dll"))
$mcmDll = First-File @((Join-Path $Workshop "2859238197\$bin\MCMv5.dll"), (Join-Path $GameFolder "Modules\Bannerlord.MBOptionScreen\$bin\MCMv5.dll"))
if (-not $diplomacyDll) { throw "Diplomacy $DiplomacyVersion not found in the Workshop or $GameFolder\Modules\Bannerlord.Diplomacy." }
if (-not $mcmDll) { throw "MCMv5.dll not found in the Workshop or $GameFolder\Modules\Bannerlord.MBOptionScreen." }
$known = @{}
foreach ($folder in $folders) {
    if (-not [IO.Directory]::Exists($folder)) { Write-Host "note  no folder $folder"; continue }
    foreach ($file in [IO.Directory]::GetFiles($folder, '*.dll')) {
        $name = [IO.Path]::GetFileNameWithoutExtension($file)
        if (-not $known.ContainsKey($name)) { $known[$name] = $file }
    }
}
# No cmdlets in here: a cmdlet that needs an assembly would ask this resolver again.
$resolver = [ResolveEventHandler] {
    param($sender, $eventArgs)
    $simple = $eventArgs.Name.Split(',')[0]
    if ($simple.EndsWith('.resources') -or -not $known.ContainsKey($simple)) { return $null }
    return [Reflection.Assembly]::LoadFrom($known[$simple])
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
try {
    $all = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance'
    $compat = [Reflection.Assembly]::LoadFrom($CompatDll)
    [void][Reflection.Assembly]::LoadFrom((Join-Path $CoopBin 'GameInterface.dll'))
    $diplomacy = [Reflection.Assembly]::LoadFrom($diplomacyDll)
    $mcm = [Reflection.Assembly]::LoadFrom($mcmDll)

    $session = $compat.GetType('DiplomacyCoopCompat.CoopSession', $true)
    Assert-True (-not $session.GetProperty('OnPlayerPc', $all).GetValue($null, $null)) 'no session runs outside a game'
    Assert-True ($null -ne $session.GetField('_tryGetContainer', $all).GetValue($null)) "Coop's session state can be read"
    Assert-True ($session.GetProperty('HasApi', $all).GetValue($null, $null)) 'this Coop has the addon API'
    $hosts = [Reflection.Assembly]::LoadFrom((Join-Path $CoopBin 'Common.dll')).GetType('Common.ModInformation', $true).GetProperty('IsServer')
    Assert-True ($hosts.PropertyType -eq [bool] -and $hosts.GetMethod.IsStatic) 'Coop says whether this game hosts'

    $find = [Func[string, Type]] { param($name) $type = $diplomacy.GetType($name); if ($null -eq $type) { $type = $mcm.GetType($name) }; return $type }
    $rules = $compat.GetType('DiplomacyCoopCompat.LoaderRules', $true)
    $names = @($rules.GetProperty('ServerNeeds', $all).GetValue($null, $null))
    $missing = $rules.GetMethod('Missing', $all).Invoke($null, [object[]]@([string[]]$names, $find))
    Assert-True ($missing.Count -eq 0) "all $($names.Count) names are there: $($missing -join ', ')"

    $compat.GetType('DiplomacyCoopCompat.DiplomacyMod', $true).GetField('Find', $all).SetValue($null, $find)
    $on = $compat.GetType('DiplomacyCoopCompat.Requests', $true).GetProperty('On', $all).GetValue($null, $null)
    Assert-True ($on -eq 'DeclareWar,MakePeace,FormPact,BreakAlliance,GrantFief,DonateGold,ReturnFief,KeepFief,CreateFaction,JoinFaction,LeaveFaction,RenameFaction,StartRebellion,GiveIn,SendMessenger') "the names of the players' buttons are there: $on"
    # Found as the module finds them, and with the arguments it gives them.
    $any = [Reflection.BindingFlags]"$all,FlattenHierarchy"
    foreach ($rule in 'WarPeace.DeclareWarConditions', 'WarPeace.MakePeaceConditions', 'NonAggressionPact.NonAggressionPactConditions') {
        $check = $find.Invoke("Diplomacy.DiplomaticAction.$rule").GetMethod('CanApplyExceptions', $any, $null,
            [Type[]]@([TaleWorlds.CampaignSystem.Kingdom], [TaleWorlds.CampaignSystem.Kingdom], [bool], [bool]), $null)
        Assert-True ($null -ne $check) "$rule can be asked for two kingdoms"
    }
    foreach ($call in @(
            @('Diplomacy.Costs.DiplomacyCostCalculator', 'DetermineCostForDeclaringWar', 'Kingdom Boolean'),
            @('Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction', 'ApplyPeace', 'Kingdom Kingdom Nullable`1 Boolean Boolean Boolean'),
            @('Diplomacy.DiplomaticAction.NonAggressionPact.FormNonAggressionPactAction', 'Apply', 'Kingdom Kingdom Boolean Boolean Nullable`1 Boolean'),
            @('Diplomacy.DiplomaticAction.DiplomaticAgreementManager', 'HasNonAggressionPact', 'Kingdom Kingdom NonAggressionPactAgreement&'),
            @('Diplomacy.Actions.GrantFiefAction', 'CanGrantFief', 'Clan String&'),
            @('Diplomacy.Actions.GrantFiefAction', 'Apply', 'Settlement Clan'),
            @('Diplomacy.ViewModel.DonateGoldVM', 'ExecutePropose', ''),
            @('Diplomacy.Actions.ReturnFiefAction', 'CanReturnFief', 'Settlement Kingdom String&'),
            @('Diplomacy.Actions.ReturnFiefAction', 'Apply', 'Settlement Kingdom'),
            @('Diplomacy.CampaignBehaviors.KeepFiefAfterSiegeBehavior', 'GetKeepFiefText', 'Settlement'),
            @('Diplomacy.Character.PlayerCharacterTraitEventExperience', 'Apply', ''),
            @('Diplomacy.CivilWar.Actions.CreateFactionAction', 'Apply', 'RebelFaction'),
            @('Diplomacy.CivilWar.Actions.StartRebellionAction', 'Apply', 'RebelFaction'),
            @('Diplomacy.CivilWar.Factions.RebelFaction', 'AddClan', 'Clan'),
            @('Diplomacy.CivilWar.Factions.RebelFaction', 'RemoveClan', 'Clan'),
            @('Diplomacy.CivilWar.Factions.RebelFaction', 'Rename', 'TextObject'),
            @('Diplomacy.CivilWar.Factions.RebelFaction', 'EnforceSuccess', ''),
            @('Diplomacy.CivilWar.Factions.RebelFaction', 'GetPlayerParticipationText', 'Boolean'),
            @('Diplomacy.CivilWar.FactionNameInquiry', 'ShowForFaction', 'TextObject Action`1'),
            @('Diplomacy.CivilWar.Actions.RecruitFactionSupportAction', 'CanRecruit', 'Clan RebelFaction TextObject& Boolean'),
            @('Diplomacy.CivilWar.Actions.RecruitFactionSupportAction', 'TryAskForSupport', 'Clan RebelFaction TextObject&'),
            @('Diplomacy.CivilWar.Actions.RecruitFactionSupportAction', 'TryBeginPersuasion', 'Clan RebelFaction TextObject&'),
            @('Diplomacy.CivilWar.Actions.RecruitFactionSupportAction', 'TryCompletePersuasion', 'FactionRecruitmentRecord Boolean TextObject&'),
            @('Diplomacy.CivilWar.FactionRecruitmentManager', 'IsPledgeValid', 'FactionRecruitmentRecord'),
            @('Diplomacy.CivilWar.FactionRecruitmentManager', 'GetPledgeDaysRemaining', 'Clan RebelFaction'))) {
        $takes = @($find.Invoke($call[0]).GetMethod($call[1], $any).GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ' '
        Assert-True ($takes -eq $call[2]) "$($call[1]) takes: $takes"
    }
    foreach ($rule in @(@('CreateFactionAction', 'Clan Nullable`1'), @('JoinFactionAction', 'Clan RebelFaction'))) {
        $checks = @($find.Invoke("Diplomacy.CivilWar.Actions.$($rule[0])").GetMethods($any) | Where-Object { $_.Name -eq 'CanApply' -and $_.GetParameters().Count -eq 2 })
        $takes = @($checks[0].GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ' '
        Assert-True ($checks.Count -eq 1 -and $takes -eq $rule[1]) "$($rule[0]) says why not for: $takes"
    }
    $faction = $find.Invoke('Diplomacy.CivilWar.Factions.RebelFaction')
    $demands = $faction.GetProperty('RebelDemandType', $any).PropertyType
    foreach ($demand in [Enum]::GetNames($demands)) {
        $kind = $find.Invoke("Diplomacy.CivilWar.Factions.${demand}Faction")
        $takes = if ($null -ne $kind) { @(@($kind.GetConstructors($all) | Where-Object { -not $_.IsStatic })[0].GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ' ' }
        Assert-True ($takes -eq 'Clan') "a $demand faction is made from: $takes"
    }
    foreach ($name in 'ParentKingdom', 'SponsorClan', 'RebelKingdom', 'AtWar', 'DateStarted', 'Name', 'OriginalFiefOwners') {
        Assert-True ($null -ne $faction.GetProperty($name, $any).GetSetMethod($true)) "a PC can set a faction's $name"
    }
    $window = @($find.Invoke('Diplomacy.ViewModel.DonateGoldVM').GetConstructors())
    $takes = @($window[0].GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ' '
    Assert-True ($window.Count -eq 1 -and $takes -eq 'Clan Action') "the gold window is made from: $takes"
    # What a player's PC reads from Diplomacy's buttons and windows, and the page it refreshes.
    if (-not $server) {
        foreach ($field in @(@('ViewModelMixin.KingdomTruceItemVMMixin', '_faction1', 'Kingdom'), @('ViewModelMixin.KingdomTruceItemVMMixin', '_faction2', 'Kingdom'),
                @('ViewModelMixin.KingdomWarItemVMMixin', '_faction2', 'Kingdom'), @('ViewModel.GrantFiefVM', '_targetHero', 'Hero'), @('ViewModel.GrantFiefVM', '_onComplete', 'Action'),
                @('ViewModel.DonateGoldVM', '_clan', 'Clan'), @('ViewModel.DonateGoldVM', '_onFinalize', 'Action'),
                @('ViewModel.ReturnFiefVM', '_targetKingdom', 'Kingdom'), @('ViewModel.ReturnFiefVM', '_onComplete', 'Action'))) {
            $is = $find.Invoke("Diplomacy.$($field[0])").GetField($field[1], $any).FieldType.Name
            Assert-True ($is -eq $field[2]) "$($field[0]) $($field[1]) is: $is"
        }
        $page = [Reflection.Assembly]::LoadFrom($known['SandBox.GauntletUI']).GetType('SandBox.GauntletUI.GauntletKingdomScreen', $true).GetProperty('DataSource', $all).PropertyType
        foreach ($tab in @(@('Diplomacy', 'RefreshDiplomacyList'), @('Clan', 'RefreshClan'))) {
            Assert-True ($null -ne $page.GetProperty($tab[0]).PropertyType.GetMethod($tab[1], $all)) "the kingdom page can refresh its $($tab[0]) tab"
        }
    }

    $constructor = $find.Invoke('Diplomacy.DiplomaticAction.NonAggressionPactAgreement').GetConstructors($all) | Where-Object { $_.GetParameters().Count -eq 4 }
    $takes = @($constructor.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ' '
    Assert-True ($takes -eq 'CampaignTime CampaignTime Kingdom Kingdom') "a pact is made from its two dates and kingdoms: $takes"

    $constructors = @($find.Invoke('Diplomacy.FiefOwnershipRecord').GetConstructors($all) | Where-Object { -not $_.IsStatic })
    $takes = @($constructors[0].GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ' '
    Assert-True ($constructors.Count -eq 1 -and $takes -eq 'Kingdom Clan Kingdom Clan CampaignTime Boolean') "a fief's change of hands is made from: $takes"
    foreach ($store in @(@('FiefProvenanceManager', '_ownershipHistory', 'String List`1'), @('CooldownManager', '_lastFiefReturnTime', 'String CampaignTime'),
            @('ExpansionismManager', '_expansionism', 'IFaction Single'))) {
        $holds = @($find.Invoke("Diplomacy.$($store[0])").GetField($store[1], $any).FieldType.GetGenericArguments() | ForEach-Object { $_.Name }) -join ' '
        Assert-True ($holds -eq $store[2]) "$($store[0]) holds: $holds"
    }
    $claimed = $find.Invoke('Diplomacy.Character.PlayerCharacterTraitEventExperience').GetField('FiefClaimed', $any)
    Assert-True ($claimed.IsStatic -and $claimed.FieldType.Name -eq 'PlayerCharacterTraitEventExperience') 'the trait for a claimed fief is there'

    $settingsType = $find.Invoke('Diplomacy.Settings')
    $values = $compat.GetType('DiplomacyCoopCompat.SettingsValues', $true)
    $one = [Activator]::CreateInstance($settingsType, $true)
    $two = [Activator]::CreateInstance($settingsType, $true)
    $values.GetMethod('TurnOffUnbuilt', $all).Invoke($null, [object[]]@($one))
    Assert-True ($settingsType.GetProperty('EnablePlayerFactionRecruitment', $all).GetValue($one, $null)) 'player faction recruitment is not turned off for co-op'
    # A value that differs from the defaults, so the travel of the settings is proven.
    $prop = $settingsType.GetProperty('InfluenceDecayPercentage', $all)
    $prop.SetValue($one, [System.Convert]::ToSingle([double]$prop.GetValue($one, $null) + 0.25), $null)
    $sent = $values.GetMethod('Write', $all).Invoke($null, [object[]]@($one))
    $differs = $sent -ne $values.GetMethod('Write', $all).Invoke($null, [object[]]@($two))
    $values.GetMethod('Set', $all).Invoke($null, [object[]]@($two, $sent))
    $back = $values.GetMethod('Write', $all).Invoke($null, [object[]]@($two))
    if ($sent -ne $back) {
        $before = $sent.Split("`n"); $after = $back.Split("`n")
        for ($i = 0; $i -lt [Math]::Max($before.Count, $after.Count); $i++) {
            if ($before[$i] -ne $after[$i]) { Write-Host "note  settings differ: '$($before[$i])' -> '$($after[$i])'" }
        }
    }
    Assert-True ($differs -and $sent -eq $back) "$($sent.Split("`n").Count) settings arrive as sent"

    # Both sides' patches on this Diplomacy, in this process only. The server's Harmony needs the server, so not in PowerShell 7.
    if (-not $server) {
        foreach ($side in 'pc', 'server') {
            $harmony = (New-Object HarmonyLib.Harmony "diplomacy.coopcompat.$side").PSObject.BaseObject
            $failed = $compat.GetType('DiplomacyCoopCompat.Patches', $true).GetMethod('Apply', $all).Invoke($null, [object[]]@($harmony, ($side -eq 'server')))
            $patched = @($harmony.GetPatchedMethods()).Count
            Assert-True ($failed.Count -eq 0 -and $patched -gt 0) "Harmony takes every patch of the $side ($patched methods): $($failed -join ', ')"
            foreach ($rule in @(@('Actions.GrantFiefAction', 'CanGrantFief'), @('FiefProvenanceManager', 'GetDispossessedClan'))) {
                $asks = @([HarmonyLib.PatchProcessor]::GetCurrentInstructions($find.Invoke("Diplomacy.$($rule[0])").GetMethod($rule[1], $any), [int]::MaxValue, $null) | ForEach-Object { $_.operand } |
                    Where-Object { $_ -is [Reflection.MethodInfo] -and $_.Name -in 'get_IsMinorFaction', 'CountsAsMinor' } | ForEach-Object { $_.Name }) -join ' '
                Assert-True ($asks -eq 'CountsAsMinor') "$($rule[1]) on the $side knows a player's clan: $asks"
            }
        }
    }
}
finally {
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}

if ($script:failures -gt 0) { throw "$script:failures check(s) failed." }
Write-Host 'All checks passed.'
