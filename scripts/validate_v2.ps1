$ErrorActionPreference = "Stop"

$version = (Get-Content -Raw "version.txt").Trim()
if ($version -ne "2.0.0") { throw "v2.0.0 release branch must contain version 2.0.0; found '$version'." }

$requiredFiles = @(
  "App.xaml.cs",
  "MainWindow.xaml",
  "ViewModels/MainViewModel.cs",
  "ViewModels/MainViewModel.Godot.cs",
  "Services/GameVersionDetector.cs",
  "Services/ModArchiveValidator.cs",
  "Services/GodotModManager.cs",
  "Services/GodotOptimizationService.cs",
  "Services/LaunchArgumentsBuilder.cs",
  "Services/ModDiscoveryService.cs",
  "Services/SaveBackupService.cs",
  "Services/CrashLogger.cs",
  "Services/StartupRecoveryService.cs",
  "Models/GameEngine.cs",
  "Models/ModItem.Godot.cs",
  "HorizonCore/HorizonCore.Runtime/HorizonGameEngineDetector.cs",
  "GodotOptimizationWindow.xaml",
  "GodotOptimizationWindow.xaml.cs",
  "MainWindow.Godot.cs",
  "catalog.schema.json",
  "catalog.json",
  "README.md"
)

foreach ($file in $requiredFiles) {
  if (-not (Test-Path -LiteralPath $file)) {
    throw "Required v2 file is missing: $file"
  }
}

$catalog = Get-Content -Raw "catalog.json" | ConvertFrom-Json
$items = @($catalog)
if ($items.Count -lt 200) { throw "Catalog unexpectedly shrank to $($items.Count) records." }

$allowed = @("godot2026", "unity_beta", "unity_legacy")
foreach ($item in $items) {
  $engine = [string]$item.engine
  if ($allowed -notcontains $engine) { throw "Catalog item '$($item.id)' has invalid engine '$engine'." }
  if ($null -eq $item.compatibilityTags) { throw "Catalog item '$($item.id)' has no compatibilityTags." }
  if ([string]::IsNullOrWhiteSpace([string]$item.installationInstructions)) {
    throw "Catalog item '$($item.id)' has no installationInstructions."
  }
}

$mainViewModel = Get-Content -Raw "ViewModels/MainViewModel.cs"
$godotVm = Get-Content -Raw "ViewModels/MainViewModel.Godot.cs"
$modService = Get-Content -Raw "Services/ModService.cs"
$online = Get-Content -Raw "Services/OnlinePresenceService.cs"
$app = Get-Content -Raw "App.xaml.cs"

foreach ($needle in @(
  "GameEngineInfo.Godot2026Build",
  "OpenGodotOptimizationCommand",
  "IsGodot2026Detected",
  "GodotModManager.ResolveModsPath"
)) {
  if (-not $mainViewModel.Contains($needle)) { throw "MainViewModel is missing v2 integration token: $needle" }
  if (-not $godotVm.Contains($needle) -and $needle -notlike "*OpenGodotOptimizationCommand*") {
    throw "Godot ViewModel is missing expected token: $needle"
  }
}

foreach ($needle in @(
  "DispatcherUnhandledException",
  "UnhandledException",
  "UnobservedTaskException",
  "CrashLogger.Write",
  "StartupRecoveryService.PrepareSafeStartup"
)) {
  if (-not $app.Contains($needle)) { throw "App.xaml.cs is missing crash/safe-mode token: $needle" }
}

foreach ($needle in @(
  "GameVersionDetector",
  "godotTarget",
  "GodotOptimizationService",
  "SaveBackupService"
)) {
  if (-not $modService.Contains($needle)) { throw "ModService is missing v2 token: $needle" }
}

if (-not $online.Contains('TimeSpan.FromSeconds(5)')) {
  throw "HorizonOnline timeout is not locked to the v2 startup-safe 5-second budget."
}

$schema = Get-Content -Raw "catalog.schema.json" | ConvertFrom-Json
if (@($schema.items.properties.engine.enum) -notcontains "godot2026") {
  throw "catalog.schema.json does not contain godot2026."
}

Write-Host "HorizonLoader v2.0.0 static release audit passed."
Write-Host "Catalog records: $($items.Count)"
