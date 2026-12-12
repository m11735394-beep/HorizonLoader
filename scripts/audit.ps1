$ErrorActionPreference = "Stop"

if (-not (Test-Path "NuGet.Config")) {
  throw "NuGet.Config is missing."
}

[xml](Get-Content -Raw -Encoding UTF8 "NuGet.Config") | Out-Null
$nuget = Get-Content -Raw -Encoding UTF8 "NuGet.Config"
if ($nuget -notmatch 'https://api\.nuget\.org/v3/index\.json') {
  throw "nuget.org source is missing."
}
if ($nuget -notmatch 'https://nuget\.bepinex\.dev/v3/index\.json') {
  throw "BepInEx NuGet source is missing."
}

$xamlFiles = @(Get-ChildItem -Path . -Recurse -Filter *.xaml -File)
if ($xamlFiles.Count -eq 0) {
  throw "No XAML files were found for validation."
}
foreach ($xamlFile in $xamlFiles) {
  try {
    [xml](Get-Content -Raw -Encoding UTF8 $xamlFile.FullName) | Out-Null
  }
  catch {
    throw "Invalid XAML XML in $($xamlFile.FullName): $($_.Exception.Message)"
  }
}

$mainXml = [xml](Get-Content -Raw -Encoding UTF8 "MainWindow.xaml")
$meaningfulTextNodes = @(
  $mainXml.SelectNodes("//text()[normalize-space(.)]")
)
if ($meaningfulTextNodes.Count -gt 0) {
  $examples = $meaningfulTextNodes |
    Select-Object -First 5 -ExpandProperty Value
  throw "MainWindow.xaml contains raw text nodes that cannot be added to a WPF UIElementCollection: $($examples -join ' | ')"
}

$app = Get-Content -Raw -Encoding UTF8 "App.xaml"
$main = Get-Content -Raw -Encoding UTF8 "MainWindow.xaml"

$settingsStart = $main.IndexOf("<!-- SETTINGS -->")
$settingsEnd = $main.IndexOf('<Border Grid.Row="1" Height="32" Margin="24,0,24,8"', $settingsStart)
if ($settingsStart -lt 0 -or $settingsEnd -le $settingsStart) {
  throw "SettingsPage markup could not be isolated for layout validation."
}
$settingsMarkup = $main.Substring($settingsStart, $settingsEnd - $settingsStart)
if ($settingsMarkup -match 'Text="{Binding HasStagedLauncherUpdate}"') {
  throw "A raw Boolean HasStagedLauncherUpdate value must not be rendered in Settings."
}
$settingsUpdateButtonCount = [regex]::Matches(
  $settingsMarkup,
  'Content="\{Binding CheckLauncherUpdateText\}"'
).Count
if ($settingsUpdateButtonCount -ne 1) {
  throw "Settings must contain exactly one Check for Updates button."
}
$launchParametersCombo = [regex]::Match(
  $settingsMarkup,
  '<ComboBox(?=[^>]*Config\.LaunchParametersMode)[^>]*>'
)
if (-not $launchParametersCombo.Success -or
    $launchParametersCombo.Value -notmatch 'HorizontalAlignment="Stretch"' -or
    $launchParametersCombo.Value -match 'Width="380"') {
  throw "The Auto launch profile selector must stretch inside its Settings card."
}
foreach ($settingsTextBlock in [regex]::Matches($settingsMarkup, '<TextBlock\b[^>]*>')) {
  if ($settingsTextBlock.Value -notmatch 'TextWrapping="Wrap"') {
    throw "Every Settings description and hint TextBlock must wrap."
  }
}

$requiredSettingsNavigation = @(
  "SettingsNavGeneral",
  "SettingsNavAppearance",
  "SettingsNavGame",
  "SettingsNavStorage",
  "SettingsNavPrivacy",
  "SettingsNavNotifications",
  "SettingsNavAbout"
)
$requiredSettingsPanels = @(
  "SettingsPanelGeneral",
  "SettingsPanelAppearance",
  "SettingsPanelGame",
  "SettingsPanelStorage",
  "SettingsPanelPrivacy",
  "SettingsPanelNotifications",
  "SettingsPanelAbout"
)
foreach ($controlName in $requiredSettingsNavigation + $requiredSettingsPanels) {
  if ($main -notmatch ('x:Name="' + [regex]::Escape($controlName) + '"')) {
    throw "The redesigned Settings page is missing $controlName."
  }
}
if ($settingsMarkup -notmatch 'x:Name="SettingsNavigationCard"' -or
    $settingsMarkup -notmatch 'x:Name="SettingsContentScroll"' -or
    $settingsMarkup -notmatch 'x:Name="CloudLanguageSearchBox"' -or
    $main -notmatch 'x:Name="SettingsSaveButton"') {
  throw "Settings navigation, scrollable content, cloud language search or sticky save action is missing."
}
$splash = Get-Content -Raw -Encoding UTF8 "SplashWindow.xaml"
$splashCode = Get-Content -Raw -Encoding UTF8 "SplashWindow.xaml.cs"
$appCode = Get-Content -Raw -Encoding UTF8 "App.xaml.cs"
$plugin = Get-Content -Raw -Encoding UTF8 "HorizonInGameMenu/Plugin.cs"
$integrityService = Get-Content -Raw -Encoding UTF8 "Services/IntegrityCheckService.cs"

if (-not (Test-Path "SplashWindow.xaml.cs") -or
    $splash -match 'CharacterSpacing=') {
  throw "SplashWindow code-behind is missing or uses a non-WPF TextBlock property."
}

if ($app -match '<ColorAnimation\b' -or $main -match '<ColorAnimation\b') {
  throw "ColorAnimation is not allowed in launcher XAML because runtime brushes may be gradients."
}

foreach ($template in [regex]::Matches($main, '(?s)<DataTemplate\b.*?</DataTemplate>')) {
  if ($template.Value -match 'Storyboard\.TargetName') {
    throw "Storyboard.TargetName is not allowed inside a DataTemplate."
  }
}

$textBoxTags = [regex]::Matches($main, '<TextBox\b[^>]*>')
$textBoxCount = $textBoxTags.Count
$sharedStyleTextBoxCount = 0
foreach ($textBoxTag in $textBoxTags) {
  if ($textBoxTag.Value -notmatch 'Style="{StaticResource DarkTextBoxStyle}"' -or
      ($textBoxTag.Value -notmatch 'Foreground="#F3F4F6"' -and
       $textBoxTag.Value -notmatch 'Foreground="#CBD5E1"') -or
      $textBoxTag.Value -notmatch 'CaretBrush="#F59E0B"' -or
      $textBoxTag.Value -notmatch 'VerticalContentAlignment="Center"' -or
      $textBoxTag.Value -notmatch 'Height="38"' -or
      $textBoxTag.Value -notmatch 'HorizontalAlignment="Stretch"') {
    throw "Every MainWindow TextBox must explicitly use the readable, vertically centered shared style and a supported light foreground."
  }
  $sharedStyleTextBoxCount++
}

if ($textBoxCount -ne 10 -or $sharedStyleTextBoxCount -ne $textBoxCount) {
  throw "All ten MainWindow TextBox controls must use the shared DarkTextBoxStyle without local overrides."
}

$searchTextBox = [regex]::Match($main, '<TextBox\b(?=[^>]*Text="{Binding SearchText,[^"]+}")[^>]*>')
$customUrlTextBox = [regex]::Match($main, '<TextBox\b(?=[^>]*Text="{Binding CustomModUrl,[^"]+}")[^>]*>')
if (-not $searchTextBox.Success -or -not $customUrlTextBox.Success) {
  throw "Catalog search and add-by-URL TextBox bindings are missing."
}

if (-not $app.Contains('<Style x:Key="DarkTextBoxStyle" TargetType="TextBox">') -or
    -not $app.Contains('<Setter Property="CaretBrush" Value="#F59E0B"/>') -or
    -not $app.Contains('TextElement.Foreground="{TemplateBinding Foreground}"') -or
    -not $app.Contains('Foreground="{TemplateBinding Foreground}"') -or
    -not $app.Contains('VerticalAlignment="Stretch"') -or
    -not $app.Contains('<Setter Property="Height" Value="38"/>')) {
  throw "DarkTextBoxStyle must explicitly bind the text host foreground and provide a 38px stretched content host."
}

if ($app -match 'CatalogSearch') {
  throw "The obsolete, separately templated CatalogSearch style must not be used."
}
$service = Get-Content -Raw -Encoding UTF8 "Services/ModService.cs"
$updateService = Get-Content -Raw -Encoding UTF8 "Services/UpdateService.cs"
$launcherLogger = Get-Content -Raw -Encoding UTF8 "Services/LauncherLogger.cs"
$viewModel = Get-Content -Raw -Encoding UTF8 "ViewModels/MainViewModel.cs"
$windowCode = Get-Content -Raw -Encoding UTF8 "MainWindow.xaml.cs"
$appConfig = Get-Content -Raw -Encoding UTF8 "Models/AppConfig.cs"
$modService = Get-Content -Raw -Encoding UTF8 "Services/ModService.cs"
$launcherService = Get-Content -Raw -Encoding UTF8 "Services/LauncherService.cs"
$integrityService = Get-Content -Raw -Encoding UTF8 "Services/IntegrityCheckService.cs"
$mainWindowCode = $windowCode
$project = Get-Content -Raw -Encoding UTF8 "HorizonLoader.csproj"
$installerProject = Get-Content -Raw -Encoding UTF8 "HorizonInstaller/HorizonInstaller.csproj"
$versionProps = Get-Content -Raw -Encoding UTF8 "Directory.Build.props"
$canonicalVersion = (Get-Content -Raw -Encoding UTF8 "version.txt").Trim()
$versionPattern = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)
$workflow = Get-Content -Raw -Encoding UTF8 ".github/workflows/build.yml"

$catalogStart = $main.IndexOf("<!-- CATALOG -->")
$catalogEnd = $main.IndexOf("<!-- INSTALLED -->", $catalogStart)
$catalogMarkup = if ($catalogStart -ge 0 -and $catalogEnd -gt $catalogStart) {
  $main.Substring($catalogStart, $catalogEnd - $catalogStart)
} else {
  ""
}
$catalogFilterStart = $catalogMarkup.IndexOf('<Border Grid.Column="0" MinWidth="230"')
$catalogResultsStart = $catalogMarkup.IndexOf('<Grid Grid.Column="1"', $catalogFilterStart)
$catalogFilterMarkup = if ($catalogFilterStart -ge 0 -and $catalogResultsStart -gt $catalogFilterStart) {
  $catalogMarkup.Substring($catalogFilterStart, $catalogResultsStart - $catalogFilterStart)
} else {
  ""
}
$catalogResultsMarkup = if ($catalogResultsStart -ge 0) {
  $catalogMarkup.Substring($catalogResultsStart)
} else {
  ""
}
if ([string]::IsNullOrWhiteSpace($catalogMarkup) -or
    [string]::IsNullOrWhiteSpace($catalogFilterMarkup) -or
    $catalogMarkup -notmatch '<ColumnDefinition Width="230" MinWidth="230"/>\s*<ColumnDefinition Width="\*"/>' -or
    $catalogFilterMarkup -notmatch 'SelectedCategory' -or
    $catalogFilterMarkup -notmatch 'SelectCategoryCommand' -or
    $catalogFilterMarkup -notmatch 'SelectedGameVersion' -or
    $catalogFilterMarkup -notmatch 'SelectGameVersionCommand' -or
    $catalogFilterMarkup -notmatch 'CatalogStatusFilter' -or
    $catalogFilterMarkup -notmatch 'SelectCatalogStatusCommand' -or
    $catalogFilterMarkup -notmatch 'CatalogSortOptions' -or
    $catalogFilterMarkup -notmatch 'CatalogViewModes' -or
    $catalogFilterMarkup -notmatch 'Background="{DynamicResource CardBackgroundBrush}"' -or
    $catalogFilterMarkup -notmatch 'BorderBrush="{DynamicResource BorderSubtleBrush}"' -or
    $catalogFilterMarkup -notmatch 'BorderThickness="1"' -or
    $catalogFilterMarkup -notmatch 'CornerRadius="{DynamicResource UiCornerRadius}"' -or
    $catalogFilterMarkup -notmatch 'Padding="12"' -or
    $catalogFilterMarkup -notmatch 'Margin="12,0,12,0"' -or
    $catalogFilterMarkup -notmatch 'Tag="loc:Categories"' -or
    $catalogFilterMarkup -notmatch 'Tag="loc:GameBuild"' -or
    $catalogResultsMarkup -notmatch 'x:Name="CatalogSearchBox"' -or
    $catalogResultsMarkup -notmatch '<ListBox Grid.Row="1"' -or
    $main -match '<!-- RIGHT FILTERS -->') {
  throw "Catalog must have a 230px localized filter sidebar and a separate searchable, virtualized results column."
}

if ($main -notmatch 'x:Name="WallpaperBackgroundLayer"' -or
    $main -notmatch 'x:Name="CustomWallpaperVideo"' -or
    $main -notmatch 'LoadedBehavior="Manual"' -or
    $main -notmatch 'UnloadedBehavior="Manual"' -or
    $main -notmatch 'Stretch="UniformToFill"' -or
    $main -notmatch 'IsMuted="True"' -or
    $main -notmatch 'MediaEnded="CustomWallpaperVideo_MediaEnded"' -or
    $appConfig -notmatch 'CustomBackgroundPath' -or
    $appConfig -notmatch 'BackgroundMediaOpacity' -or
    $appConfig -notmatch 'CardBackdropOpacity' -or
    $windowCode -notmatch 'CustomWallpaperVideo\.Position = TimeSpan\.Zero' -or
    $windowCode -notmatch 'IsVisibleChanged' -or
    $windowCode -notmatch 'WindowState != WindowState\.Minimized' -or
    $windowCode -notmatch 'Process\.GetProcessesByName\("TheLongDrive"\)') {
  throw "Custom video/image wallpaper persistence, looping and pause/resume behavior is incomplete."
}

if ($main -notmatch 'Value="#334155"' -or
    $main -notmatch 'Value="#94A3B8"' -or
    $main -notmatch 'Value="{DynamicResource AccentBrush}"') {
  throw "ToggleSwitch must use muted slate colors when off and the active accent brush when on."
}

if (-not (Test-Path "Services/IntegrityCheckService.cs") -or
    $integrityService -notmatch 'VerifyAndRepairAsync' -or
    $integrityService -notmatch 'ComputeSha256Async' -or
    $integrityService -notmatch 'RestoreLauncherPayloadFromLatestReleaseAsync' -or
    $integrityService -notmatch 'BepInEx.Backend.zip' -or
    $integrityService -notmatch 'EnsureLegacyDependenciesAsync' -or
    $integrityService -notmatch 'HorizonInGameMenu.dll') {
  throw "IntegrityCheckService is missing core/repair/release/dependency verification."
}

if ($main -notmatch 'IntegrityResults' -or
    $main -notmatch 'VerifyIntegrityCommand' -or
    $main -notmatch 'IntegrityCheckTitleText' -or
    $viewModel -notmatch 'VerifyIntegrity' -or
    $viewModel -notmatch 'IntegrityCheckService') {
  throw "The Settings integrity verification UI/command is missing."
}


$catalogItems = Get-Content -Raw -Encoding UTF8 "catalog.json" | ConvertFrom-Json
if ($catalogItems.Count -lt 112) {
  throw "The root catalog.json must contain at least 112 mod records."
}
$legacyMultiTool = $catalogItems | Where-Object { $_.id -eq "m-ultitool-2023-legacy" }
if ($null -eq $legacyMultiTool -or
    $legacyMultiTool.supportedGameVersion -ne "2023 Legacy" -or
    $legacyMultiTool.fileName -ne "SpawnerTLD.dll" -or
    [long]$legacyMultiTool.fileSize -ne 39424) {
  throw "The 2023 Legacy M-ultiTool/SpawnerTLD catalog entry is missing or incorrect."
}

$currentMultiTool = $catalogItems | Where-Object { $_.id -eq "m-ultitool-2024-test" }
if ($null -eq $currentMultiTool -or
    $currentMultiTool.supportedGameVersion -ne "V2024.11.26b_test" -or
    $currentMultiTool.version -ne "v4.0.1") {
  throw "The current M-ultiTool 2024 Test record is missing or incorrect."
}

$currentTagged = @($catalogItems | Where-Object {
  $_.supportedGameVersion -eq "V2024.11.26b_test"
})
$currentIds = @($currentTagged | ForEach-Object { $_.id })
if ($currentTagged.Count -ne 1 -or
    $currentIds -notcontains "m-ultitool-2024-test") {
  throw "V2024.11.26b_test must contain only M-ultiTool 2024 Test in the visible catalog."
}

$hiddenLoader = $catalogItems | Where-Object {
  $_.id -eq "bepinex5" -or $_.name -eq "BepInEx 5 Base Loader"
}
if ($null -ne $hiddenLoader) {
  throw "BepInEx 5 must remain an internal HorizonCore dependency and must not appear in catalog.json."
}

if (-not (Test-Path "mods_mirror/m-ultitool-2023-legacy/SpawnerTLD.dll") -or
    (Get-Item "mods_mirror/m-ultitool-2023-legacy/SpawnerTLD.dll").Length -ne 39424) {
  throw "The first-party 2023 Legacy SpawnerTLD DLL mirror is missing or has the wrong size."
}

foreach ($catalogItem in $catalogItems) {
  if ([string]::IsNullOrWhiteSpace($catalogItem.id) -or
      [string]::IsNullOrWhiteSpace($catalogItem.name) -or
      [string]::IsNullOrWhiteSpace($catalogItem.downloadUrl) -or
      [long]$catalogItem.fileSize -le 0 -or
      $catalogItem.downloadUrl -notmatch '^https://raw\.githubusercontent\.com/m11735394-beep/HorizonLoader/main/mods_mirror/.+\.(dll|zip)$') {
    throw "catalog.json contains an incomplete or unverified first-party mod record: $($catalogItem.id)"
  }
}

if ($service -notmatch 'PropertyNameCaseInsensitive\s*=\s*true' -or
    $service -notmatch 'TryLoadBundledCatalogAsync' -or
    $service -notmatch 'DeserializeCatalogItems' -or
    $service -notmatch 'MergeCatalogItems\(catalog, bundledCatalog' -or
    $project -notmatch '<Content Include="catalog\.json" CopyToOutputDirectory="PreserveNewest"\s*/>' -or
    $project -notmatch 'CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory>' -or
    $viewModel -notmatch 'RefreshCatalogAsync' -or
    $main -notmatch 'RefreshCatalogCommand' -or
    $main -notmatch 'Foreground="#F3F4F6"') {
  throw "Catalog case-insensitive parsing, offline bundled fallback, publish copy or readable refresh button is missing."
}

if ($launcherService -notmatch 'BepInExDoorstopTargetAssembly' -or
    $launcherService -notmatch 'target_assembly' -or
    $launcherService -notmatch 'targetAssembly=' -or
    $launcherService -notmatch 'UnityDoorstop' -or
    $launcherService -notmatch 'EnsureBepInExDoorstopConfig' -or
    $launcherService -notmatch 'IsValidBepInExDoorstopConfig' -or
    $launcherService -notmatch 'TargetAssemblyRegex' -or
    $integrityService -notmatch 'RequiresExtractedDll' -or
    $integrityService -notmatch 'LegacyZipModsThatRequireExtractedDll' -or
    $integrityService -notmatch 'BepInEx' -or
    $integrityService -notmatch 'patchers' -or
    $integrityService -notmatch 'HorizonCore.Preloader.dll') {
  throw "Doorstop normalization or extracted-DLL integrity repair is incomplete."
}

if ($service -notmatch 'BepInEx\.Preloader\.dll' -or
    $service -notmatch 'BepInEx\.dll' -or
    $service -notmatch 'doorstop_config\.ini' -or
    $service -notmatch 'HasBepInExInstallation\(gamePath\)' -or
    $service -notmatch 'EnsureBepInExInstallationAsync' -or
    $service -notmatch 'IsProtectedBepInExCoreArchiveFile' -or
    $service -notmatch 'IsProtectedBepInExCoreFile' -or
    $service -notmatch 'HasBepInExInstallation\(fullGamePath\)' -or
    $service -notmatch 'await EnsureBepInExInstallationAsync\(' -or
    $service -notmatch 'HasBepInExInstallation\(gamePath\)\)' -or
    $service -notmatch 'HorizonCoreBackendArchiveName' -or
    $service -notmatch 'InstallHorizonCoreEngineAsync') {
  throw "HorizonCore system engine deployment, internal runtime integrity or automatic backend repair is incomplete."
}

$bepInExArchivePath = "mods_mirror/bepinex5/BepInEx_win_x64_5.4.23.2.zip"
if (-not (Test-Path $bepInExArchivePath)) {
  throw "The verified BepInEx 5 x64 package is missing from mods_mirror."
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$bepInExArchive = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path $bepInExArchivePath))
try {
  $bepInExEntries = @($bepInExArchive.Entries | ForEach-Object { $_.FullName.Replace('\\', '/') })
  $hasBepInExCore = @($bepInExEntries | Where-Object {
    $_ -match '(^|/)BepInEx/core/(BepInEx\.Preloader|BepInEx)\.dll$'
  }).Count -gt 0
  $hasWinHttp = @($bepInExEntries | Where-Object {
    $_ -match '(^|/)winhttp\.dll$'
  }).Count -gt 0
  $hasDoorstopConfig = @($bepInExEntries | Where-Object {
    $_ -match '(^|/)doorstop_config\.ini$'
  }).Count -gt 0
  if (-not $hasBepInExCore -or -not $hasWinHttp -or -not $hasDoorstopConfig) {
    throw "The BepInEx 5 ZIP must contain BepInEx/core, winhttp.dll and doorstop_config.ini."
  }
}
finally {
  $bepInExArchive.Dispose()
}

if ($windowCode -notmatch 'ContentRendered' -or
    $windowCode -notmatch '_startupInitializationStarted' -or
    $windowCode -notmatch 'InitializeBeforeDisplayAsync' -or
    $windowCode -match 'Loaded\s*\+=\s*async') {
  throw "Main window must share deferred startup initialization with the splash screen."
}

if ($appCode -notmatch 'window\.Show\(\)' -or
    $appCode -notmatch 'await Task\.Yield\(\)' -or
    $appCode -match 'Task\.WhenAll\(initialization' -or
    $appCode -match 'TimeSpan\.FromMilliseconds\(1200\)' -or
    $windowCode -notmatch 'ContentRendered \+=' -or
    $windowCode -notmatch 'AnimateWindowContentEntry\(\)' -or
    $windowCode -notmatch 'TimeSpan\.FromMilliseconds\(160\)') {
  throw "The main window must be shown immediately, then initialized after ContentRendered with a 160 ms reveal animation."
}

if ($viewModel -notmatch 'LoadCatalogCacheAsync' -or
    $viewModel -notmatch 'RefreshCatalogInBackgroundAsync' -or
    $viewModel -notmatch 'Task\.Run\(' -or
    $viewModel -notmatch 'RefreshCacheSizeInBackgroundAsync') {
  throw "Cached first paint and deferred background initialization are missing."
}

if ($main -notmatch '<Grid x:Name="MainHeader" Grid.Row="0" Height="36"' -or
    $main -notmatch '(?s)<Grid x:Name="NavigationWorkingArea" Grid.Row="1".*?<Grid.ColumnDefinitions>\s*<ColumnDefinition Width="Auto"/>\s*<ColumnDefinition Width="\*"/>\s*<ColumnDefinition Width="Auto"/>\s*</Grid.ColumnDefinitions>\s*<Grid.RowDefinitions>\s*<RowDefinition Height="Auto"/>\s*<RowDefinition Height="\*"/>\s*<RowDefinition Height="Auto"/>' -or
    $main -notmatch 'x:Name="MainContentHost" Grid.Column="1" Grid.Row="1"' -or
    $main -notmatch 'PreviewMouseLeftButtonDown="NavigationDragHandle_MouseLeftButtonDown"' -or
    $main -notmatch 'PreviewMouseMove="NavigationDragHandle_MouseMove"' -or
    $main -notmatch 'PreviewMouseLeftButtonUp="NavigationDragHandle_MouseLeftButtonUp"' -or
    $main -notmatch 'MinWidth="32" MinHeight="32" Width="32" Height="32"' -or
    $windowCode -notmatch 'handle\.CaptureMouse\(\)' -or
    $windowCode -notmatch 'NavigationDragHandle\.ReleaseMouseCapture\(\)' -or
    $windowCode -notmatch 'Grid\.SetColumn\(MainSidebar, horizontal\s*\?\s*1\s*:\s*vm\.Config\.NavigationPosition == "Right" \? 2 : 0\)' -or
    $windowCode -notmatch 'Grid\.SetRow\(MainSidebar, vm\.Config\.NavigationPosition switch' -or
    $windowCode -notmatch 'GetDockZoneAt\(' -or
    $windowCode -notmatch 'vm\.Config\.NavigationPosition = _activeDockZone' -or
    $windowCode -notmatch 'vm\.Config\.NavigationStyle = "Docked"' -or
    $windowCode -notmatch 'private void FinishNavigationDrag' -or
    $viewModel -notmatch 'NavigationStyleSchemaVersion < 1' -or
    $appConfig -notmatch 'NavigationStyleSchemaVersion') {
  throw "Header/work-area separation, non-overlapping navigation docking, mouse capture or Docked profile migration is incomplete."
}

foreach ($requiredPublishSetting in @(
  '<PublishReadyToRun>true</PublishReadyToRun>',
  '<TieredCompilation>true</TieredCompilation>',
  '<EnableCompressionInSingleFile>false</EnableCompressionInSingleFile>'
)) {
  if ($project -notmatch [regex]::Escape($requiredPublishSetting)) {
    throw "Fast startup publish setting is missing: $requiredPublishSetting"
  }
}

if ($app -notmatch 'x:Key="CardBackgroundBrush"' -or
    $app -notmatch 'x:Key="PanelBackgroundBrush"' -or
    $app -notmatch 'x:Key="PrimaryTextBrush"' -or
    $app -notmatch 'x:Key="SecondaryTextBrush"' -or
    $app -notmatch 'x:Key="BorderSubtleBrush"' -or
    -not $windowCode.Contains('SetThemeBrushResource("CardBackgroundBrush"') -or
    -not $windowCode.Contains('SetThemeBrushResource("PanelBackgroundBrush"') -or
    -not $windowCode.Contains('SetThemeBrushResource("PrimaryTextBrush"') -or
    -not $windowCode.Contains('SetThemeBrushResource("SecondaryTextBrush"') -or
    -not $windowCode.Contains('SetThemeBrushResource("BorderSubtleBrush"') -or
    $main -notmatch 'x:Name="NavigationOrderList"' -or
    $windowCode -notmatch 'private void ApplyNavigationOrder' -or
    $windowCode -notmatch 'private void RebuildNavigationOrderEditor' -or
    $windowCode -notmatch 'NavigationOrderMove_Click' -or
    $appConfig -notmatch 'NavItemsOrder') {
  throw "Theme brush refresh or persisted navigation order support is incomplete."
}

if ($service -notmatch 'ProcessPriorityClass\.High' -or
    $service -notmatch 'GetAutoPerformanceProfile' -or
    $service -notmatch 'Fatal, Error, Warning, Message, Info' -or
    $service -notmatch 'D3DSCache' -or
    $service -notmatch 'Unity.*cache') {
  throw "The game FPS boost and temporary-cache maintenance are incomplete."
}

$obsoleteAppId = '705' + '970'
if ($service -notmatch 'steam_appid\.txt' -or
    $service -notmatch 'File\.WriteAllText\(steamAppIdPath, "1017180"' -or
    $service -notmatch 'File\.ReadAllText\(steamAppIdPath\)' -or
    $service -notmatch 'IsSteamLibraryPath\(gamePath\)' -or
    $service -notmatch 'steam://rungameid/1017180' -or
    $service -notmatch 'UseShellExecute = true' -or
    $service.Contains($obsoleteAppId)) {
  throw "Steam AppID creation, stale-ID repair, or the official Steam launch protocol is incorrect."
}

if ($service -notmatch 'releases\?per_page=100' -or
    $service -notmatch 'CheckForLauncherUpdateAsync' -or
    $service -notmatch 'TryParseLauncherReleaseVersion' -or
    $service -notmatch 'Version.TryParse' -or
    $service -notmatch 'OrderByDescending\(candidate => candidate.Version\)' -or
    $service -notmatch 'release => !release.Draft && !release.Prerelease' -or
    $service -notmatch 'AppConfig.LauncherVersion' -or
    $service -notmatch 'LauncherLogger.Info' -or
    $service -notmatch 'CacheControl.NoCache' -or
    $service -notmatch 'HorizonLoader-win-x64\.zip' -or
    $service -notmatch 'DownloadAndStageLauncherUpdateAsync' -or
    $service -notmatch 'Environment\.SpecialFolder\.LocalApplicationData' -or
    $service -notmatch 'UpdateStaging' -or
    $service -notmatch 'ZipFile\.OpenRead' -or
    $service -notmatch 'ExtractToFile' -or
    $service -notmatch 'StartRobocopyLauncherUpdate' -or
    $service -notmatch '_updateService' -or
    $service -notmatch 'OpenLauncherUpdateFolderAsync' -or
    -not $launcherLogger.Contains('AppConfig.AppDirectory') -or
    -not $launcherLogger.Contains('File.AppendAllText') -or
    -not $updateService.Contains('Start-Process -FilePath $TargetExe -WorkingDirectory $TargetDir') -or
    -not $updateService.Contains('ParentPid') -or
    -not $updateService.Contains('Start-Sleep -Milliseconds 1000') -or
    -not $updateService.Contains('Encoding.Unicode.GetBytes(script)') -or
    -not $updateService.Contains('Convert.ToBase64String') -or
    -not $updateService.Contains('ArgumentList.Add("-EncodedCommand")') -or
    -not $updateService.Contains('var targetExecutable = Path.Combine(targetDirectory, "HorizonLoader.exe")') -or
    -not $updateService.Contains('Remove-Item -LiteralPath $SourceDir -Recurse -Force') -or
    $updateService.Contains('ArgumentList.Add("-File")') -or
    -not $appCode.Contains('HorizonLoader автоматично перезапускається з оновленої папки')) {
  throw "The launcher updater must compare the running EXE version against the highest stable GitHub release, log both versions, and preserve its safe staging/robocopy installation flow."
}

if ($viewModel -notmatch 'CheckForLauncherUpdate' -or
    $viewModel -notmatch 'UpdateLauncherNow' -or
    $viewModel -notmatch 'StartRobocopyLauncherUpdate' -or
    $viewModel -notmatch 'Application\.Current\?\.Shutdown' -or
    $viewModel -notmatch 'OpenLauncherUpdateFolder' -or
    $viewModel -notmatch 'HasStagedLauncherUpdate' -or
    $appConfig -notmatch 'LauncherVersion' -or
    $appConfig -notmatch 'Environment\.ProcessPath' -or
    $appConfig -notmatch 'FileVersionInfo\.GetVersionInfo' -or
    $viewModel -notmatch 'AppConfig\.LauncherVersion' -or
    $viewModel -notmatch 'AppVersionBadgeText => CurrentLauncherVersion' -or
    $viewModel -notmatch 'LauncherLogger\.Error' -or
    $viewModel -notmatch 'LauncherLogger\.Warning' -or
    $main -notmatch 'CheckForLauncherUpdateCommand' -or
    $main -notmatch 'UpdateLauncherNowCommand' -or
    $main -notmatch 'OpenLauncherUpdateFolderCommand' -or
    $main -notmatch 'CurrentLauncherVersionText' -or
    $main -notmatch 'LauncherUpdateStatus' -or
    $main -match 'Text="\{Binding HasStagedLauncherUpdate\}"') {
  throw "The About card is missing user-triggered checking, staging status, or the open-update-folder action."
}

if ($workflow -notmatch 'softprops/action-gh-release@v2' -or
    $workflow -notmatch 'contents:\s+write' -or
    $workflow -notmatch 'make_latest:\s+true' -or
    $workflow -notmatch 'draft:\s+false' -or
    $workflow -notmatch 'prerelease:\s+false' -or
    $workflow -notmatch 'generate_release_notes:\s+true' -or
    $workflow -notmatch 'needs\.build\.outputs\.release_tag' -or
    $workflow -notmatch 'version\.txt' -or
    $workflow -notmatch 'release_tag=v\$version' -or
    $workflow -notmatch 'assembly_version=\$version' -or
    $workflow -notmatch 'file_version=\$version' -or
    $workflow -notmatch 'HorizonLoader\.zip' -or
    $workflow -notmatch 'HorizonInstaller\.exe' -or
    $workflow -notmatch 'git tag -f "\$RELEASE_TAG" "\$GITHUB_SHA"' -or
    $workflow -notmatch 'target_commitish: \$\{\{ github\.sha \}\}' -or
    $workflow -match 'github\.run_number|GITHUB_RUN_NUMBER' -or
    $workflow -notmatch 'git log -n 5') {
  throw "Canonical version properties, exact release tags and complete stable release assets are incomplete."
}

$selfSigningCommand = 'New' + '-SelfSignedCertificate'
$genericSelfSigningCommand = 'New' + '-SelfSigned'
if ($workflow.Contains($selfSigningCommand) -or
    $workflow.Contains($genericSelfSigningCommand)) {
  throw "Temporary self-signed certificate generation must not be part of the release workflow."
}

if ($main -notmatch 'Config\.EnableUnityPerformanceMode' -or
    $main -notmatch 'Повне дискове логування HorizonCore Engine' -or
    $main -notmatch 'ClearGameCacheCommand' -or
    $main -match 'OptimizeBepInExLogging') {
  throw "FPS Boost settings card or its commands are missing."
}

if (-not $service.Contains('GetAutoPerformanceProfile') -or
    -not $service.Contains('Environment.ProcessorCount') -or
    -not $service.Contains('GC.GetGCMemoryInfo()') -or
    -not $service.Contains('ProcessPriorityClass.AboveNormal') -or
    -not $service.Contains('ProcessPriorityClass.High') -or
    -not $service.Contains('ProcessorAffinity') -or
    -not $service.Contains('MinWorkingSet') -or
    -not $service.Contains('Uri.EscapeDataString') -or
    -not $service.Contains('steam://rungameid/1017180')) {
  throw "Automatic PC profiling and clean Steam/manual launch parameter handling are incomplete."
}

if (-not $viewModel.Contains('LaunchParametersMode') -or
    -not $viewModel.Contains('ManualLaunchArguments') -or
    -not $viewModel.Contains('AutoLaunchProfileText') -or
    -not $viewModel.Contains('private async Task LaunchGame()') -or
    -not $main.Contains('Автопідбір під мій ПК') -or
    -not $main.Contains('Ручні параметри запуску') -or
    -not $main.Contains('Config.ManualLaunchArguments')) {
  throw "Automatic/manual launch parameter controls are missing."
}

if ($project -notmatch '<PublishSingleFile>false</PublishSingleFile>' -or
    $project -match '<PublishSingleFile>true</PublishSingleFile>' -or
    $project -notmatch '<AssemblyTitle>HorizonLoader</AssemblyTitle>' -or
    $project -notmatch '<Product>HorizonLoader — Mod Manager for The Long Drive</Product>' -or
    $project -notmatch '<Company>HorizonLoader Open Source</Company>' -or
    $project -notmatch '<Copyright>Copyright © 2024-2026 HorizonLoader</Copyright>' -or
    $project -notmatch '<Description>Open-source mod manager and launcher for The Long Drive</Description>' -or
    $versionProps -notmatch 'version\.txt' -or
    $versionProps -notmatch [regex]::Escape('<Version>$(HorizonLoaderVersion)</Version>') -or
    $canonicalVersion -notmatch $versionPattern -or
    $workflow -notmatch 'version\.txt' -or
    $workflow -notmatch [regex]::Escape($versionPattern) -or
    $workflow -match 'github\.run_number|GITHUB_RUN_NUMBER' -or
    $project -notmatch [regex]::Escape('<Version>$(HorizonLoaderVersion)</Version>') -or
    $installerProject -notmatch [regex]::Escape('<Version>$(HorizonLoaderVersion)</Version>') -or
    $project -notmatch [regex]::Escape('<AssemblyVersion>$(HorizonLoaderVersion)</AssemblyVersion>') -or
    $project -notmatch [regex]::Escape('<FileVersion>$(HorizonLoaderVersion)</FileVersion>') -or
    $project -notmatch [regex]::Escape('<InformationalVersion>$(Version)</InformationalVersion>') -or
    $installerProject -notmatch [regex]::Escape('<AssemblyVersion>$(HorizonLoaderVersion)</AssemblyVersion>') -or
    $installerProject -notmatch [regex]::Escape('<FileVersion>$(HorizonLoaderVersion)</FileVersion>') -or
    $installerProject -notmatch [regex]::Escape('<InformationalVersion>$(Version)</InformationalVersion>')) {
  throw "Non-single-file publishing or canonical semantic-version metadata is missing."
}

if ($service -match '-p:PublishSingleFile=true' -or
    $project -match '<PublishSingleFile>true</PublishSingleFile>') {
  throw "Single-file publishing must remain disabled."
}
$plugin = Get-Content -Raw -Encoding UTF8 "HorizonInGameMenu/Plugin.cs"
$loaderProject = Get-Content -Raw -Encoding UTF8 "HorizonLoader.csproj"
$companionProject = Get-Content -Raw -Encoding UTF8 "HorizonInGameMenu/HorizonInGameMenu.csproj"
$service = Get-Content -Raw -Encoding UTF8 "Services/ModService.cs"
$coreRuntime = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/HorizonCorePlugin.cs"
$runtimeSupport = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/LegacyRuntimeSupport.cs"
$coreCompatibility = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/LegacyCompatibility.cs"
$companionPresence = Get-Content -Raw -Encoding UTF8 "HorizonInGameMenu/OnlinePresenceService.cs"
$launcherPresence = Get-Content -Raw -Encoding UTF8 "Services/OnlinePresenceService.cs"
$appConfig = Get-Content -Raw -Encoding UTF8 "Models/AppConfig.cs"
$viewModel = Get-Content -Raw -Encoding UTF8 "ViewModels/MainViewModel.cs"
$presenceWorker = Get-Content -Raw -Encoding UTF8 "docs/cloudflare-presence-worker.js"

if ($companionProject -notmatch '<TargetFramework>netstandard2.0</TargetFramework>' -or
    $loaderProject -notmatch 'netstandard2.0\\HorizonInGameMenu.dll' -or
    $workflow -notmatch 'netstandard2.0/HorizonInGameMenu.dll') {
  throw "The in-game companion must target and bundle .NET Standard 2.0."
}

if ($app -match "BannerScale" -or $main -match "BannerScale") {
  throw "BannerScale reference remains in XAML."
}

$templates = [regex]::Matches($main, "(?s)<DataTemplate\b.*?</DataTemplate>")
foreach ($template in $templates) {
  if ($template.Value -match "Storyboard\.TargetName") {
    throw "Storyboard.TargetName found inside a DataTemplate."
  }
}

if ($loaderProject -notmatch 'Compile Remove="HorizonInGameMenu') {
  throw "HorizonLoader.csproj does not exclude HorizonInGameMenu sources."
}

if ($plugin -match "\binit\s*;") {
  throw "init-only property detected in netstandard2.0 companion."
}

if ($plugin -notmatch 'Mathf.Clamp\(Screen.width \* 0.78f, 760f, 1180f\)' -or
    $plugin -notmatch 'Mathf.Clamp\(Screen.height \* 0.80f, 520f, 820f\)' -or
    $plugin -notmatch 'OverlayColor' -or
    $plugin -notmatch 'HORIZON OVERLAY' -or
    $plugin -notmatch 'Time.unscaledDeltaTime' -or
    $plugin -notmatch '_wasCursorVisible' -or
    $plugin -notmatch '_prevLockState' -or
    $plugin -notmatch 'OverlayTab.MyMods' -or
    $plugin -notmatch 'OverlayTab.Catalog' -or
    $plugin -notmatch 'OverlayTab.Notes' -or
    $plugin -notmatch 'private void DrawSidebar\(' -or
    $plugin -notmatch 'BackupSavesAsync' -or
    $plugin -notmatch 'DownloadCatalogItemAsync' -or
    $plugin -notmatch 'ingame_notes.txt' -or
    $plugin -notmatch 'GUI.TextArea') {
  throw "The responsive Steam-style in-game overlay feature set is incomplete."
}

if ($companionProject -notmatch 'UnityEngine\.Modules" Version="2021\.3\.33" IncludeAssets="compile"') {
  throw "UnityEngine.Modules compile-only reference is missing."
}

if ($companionProject -notmatch 'BepInEx\.Core" Version="5\.4\.21" IncludeAssets="compile"') {
  throw "BepInEx.Core compile-only reference is missing."
}

$emulator = Get-Content -Raw -Encoding UTF8 "HorizonInGameMenu/LegacyEmulator.cs"
if ($companionProject -notmatch 'Reference Include="Mono\.Cecil"' -or
    $companionProject -notmatch '<Private>false</Private>' -or
    $companionProject -notmatch 'BepInExCoreDirectory.*BepInEx\\core' -or
    $companionProject -notmatch 'mono\.cecil\\0\.11\.5\\lib\\netstandard2\.0\\Mono\.Cecil\.dll' -or
    $emulator -notmatch 'AssemblyDefinition\.ReadAssembly' -or
    $emulator -notmatch 'GetMainScriptInstance' -or
    $emulator -notmatch 'GetMissingFieldValue' -or
    $plugin -notmatch 'Assembly\.Load\(translatedBytes\)' -or
    $plugin -notmatch 'PrepareLegacyModInstance' -or
    $plugin -notmatch 'Емулятор 2023' -or
    $main -notmatch 'Config\.EnableLegacyCompatibilityEmulator') {
  throw "Legacy 2023-to-2024 compatibility emulator or Mono.Cecil reference is incomplete."
}

if ($companionProject -notmatch 'LegacyRuntimeSupport\.cs' -or
    $coreRuntime -notmatch 'LegacyAssemblyDependencyOrder\.Sort' -or
    $coreRuntime -notmatch 'DatabaseLoadSucceeded' -or
    $coreRuntime -notmatch 'HasPendingLegacyDatabaseCallbacks' -or
    $coreRuntime -notmatch 'IsLegacyModReadyForRuntimeCallbacks' -or
    $plugin -notmatch 'LegacyAssemblyDependencyOrder\.Sort' -or
    $plugin -notmatch 'HasPendingEmbeddedLegacyDatabaseCallbacks' -or
    $plugin -notmatch 'IsEmbeddedLegacyModReadyForRuntimeCallbacks' -or
    $runtimeSupport -notmatch 'AssemblyDefinition\.ReadAssembly' -or
    $runtimeSupport -notmatch 'AssemblyReferences' -or
    $runtimeSupport -notmatch 'LegacyReflectionShim' -or
    $emulator -notmatch 'LegacyReflectionShim\.GetMethodSafe' -or
    $coreCompatibility -notmatch 'LegacyReflectionShim\.GetMethodSafe') {
  throw "Classic TLDLoader dependency ordering, dbLoad gating or ambiguous reflection compatibility is incomplete."
}

if ($appConfig -match 'DefaultPresenceEndpointUrl|OnlinePresenceEndpoint|NormalizePresenceEndpoint' -or
    $launcherPresence -notmatch 'DefaultEndpoint = "https://horizon-online\.moshakm\.workers\.dev"' -or
    $launcherPresence -notmatch 'X-Horizon-Client' -or
    $launcherPresence -notmatch 'HorizonLoader-Client-2026' -or
    $launcherPresence -notmatch 'TryAddWithoutValidation' -or
    $launcherPresence -notmatch 'CheckConnectionAsync' -or
    $launcherPresence -notmatch 'presence\.Ok' -or
    $companionPresence -notmatch 'DefaultEndpoint = "https://horizon-online\.moshakm\.workers\.dev"' -or
    $companionPresence -notmatch 'X-Horizon-Client' -or
    $companionPresence -notmatch 'HorizonLoader-Client-2026' -or
    $companionPresence -notmatch 'TryAddWithoutValidation' -or
    $viewModel -notmatch 'GameModeStatusText' -or
    $viewModel -notmatch 'LauncherPresenceCount' -or
    $viewModel -match 'OnlinePresenceEndpoint|CheckPresenceConnectionAsync|PresenceConnectionTestStatus' -or
    $viewModel -notmatch 'new OnlinePresenceService' -or
    $main -match 'OnlinePresenceEndpoint|PresenceConnectionTestStatus|CheckPresenceConnectionCommand' -or
    $main -notmatch 'Config\.ShowOnlineCounterInHeader' -or
    $main -notmatch 'GameModeStatusText' -or
    $presenceWorker -notmatch 'X-Horizon-Client' -or
    $presenceWorker -notmatch 'HorizonLoader-Client-2026' -or
    $presenceWorker -notmatch 'error: "forbidden"' -or
    $presenceWorker -notmatch '}, 403\)') {
  throw "HorizonOnline privacy hardening is incomplete: endpoint remains configurable or the required client header/403 guard is missing."
}

$searchRequests = [regex]::Matches($service, 'api\.github\.com/search/repositories\?').Count
if ($searchRequests -ne 4 -or
    -not $service.Contains('q=%22The+Long+Drive%22&sort=updated&per_page=100') -or
    -not $service.Contains('q=%22TheLongDrive%22&sort=updated&per_page=100') -or
    -not $service.Contains('q=topic:the-long-drive&per_page=100') -or
    -not $service.Contains('q=%22TLD%22+mod+OR+plugin+OR+loader&per_page=100') -or
    -not $service.Contains('github-mod-discovery-v2.json') -or
    -not $service.Contains('tldloader-community-json-v2.json') -or
    -not $service.Contains('catalog_cache_v2.json') -or
    -not $service.Contains('CommunityTldJsonCacheDuration') -or
    -not $service.Contains('CatalogCacheDuration')) {
  throw "Catalog discovery must use the four requested 100-result searches with versioned one-hour caches."
}

if ($service -notmatch 'LegacyTldRegistryUrl' -or
    $service -notmatch 'WorkshopTLDMods/-/raw/WorkshopDatabase8\.6/Workshop/modlist_3\.json' -or
    $service -notmatch '2023 Legacy') {
  throw "The legacy TLDModLoader registry integration is missing."
}

if ($service -notmatch 'ScanLocalModsAsync' -or
    $service -notmatch 'BepInEx.*plugins' -or
    $service -notmatch 'TheLongDrive.*Mods' -or
    $service -notmatch '\.dll\.disabled') {
  throw "Automatic local mod scanning is missing."
}

if ($service -notmatch 'IsNexusModsUrl' -or
    $service -notmatch 'og:title' -or
    $service -notmatch 'og:image' -or
    $service -notmatch 'og:description') {
  throw "Nexus Mods OpenGraph metadata support is missing."
}

if ($service -notmatch '_githubReleaseCache' -or
    $service -notmatch 'GetGitHubReleaseAsync') {
  throw "Lazy, cached release lookup is missing."
}

if ($service -notmatch 'github-mod-discovery-v2\.json' -or
    $service -notmatch 'TimeSpan\.FromHours\(1\)') {
  throw "One-hour persistent GitHub search cache is missing."
}

if ($service -notmatch '"HideManagerGameObject",\s*"false"' -or
    $service -notmatch '"Enabled",\s*"true"' -or
    $service -notmatch '"LogLevels",\s*"Fatal, Error, Warning, Message, Info"') {
  throw "BepInEx Chainloader and full disk logging configuration is missing."
}

if ($plugin -notmatch 'HorizonInGameMenuHost' -or
    $plugin -notmatch 'HideFlags\.HideAndDontSave' -or
    $plugin -notmatch 'HorizonOverlayBehaviour') {
  throw "Persistent in-game overlay host is missing."
}

foreach ($requiredOverlayToken in @(
  '_wasCursorVisible',
  '_prevLockState',
  'Cursor.visible = _wasCursorVisible',
  'Cursor.lockState = _prevLockState',
  'Mathf.Clamp(Screen.width * 0.78f, 760f, 1180f)',
  'Mathf.Clamp(Screen.height * 0.80f, 520f, 820f)',
  'new Color(0.005f, 0.008f, 0.012f, 0.54f)',
  'const float sidebarWidth = 198f',
  'GUILayout.BeginScrollView',
  'private void DrawSidebar()',
  'private void RefreshOverlayCaches()',
  'now + 0.5f',
  'now + 0.75f',
  'HORIZON OVERLAY',
  'DateTime.Now.ToString',
  'Time.unscaledDeltaTime',
  'e.Use',
  'Мої моди',
  'Каталог',
  'Нотатки',
  'Зробити швидкий бекап сейву',
  'Завантажити в гру',
  'ingame_notes.txt'
)) {
  if ($plugin -notmatch [regex]::Escape($requiredOverlayToken)) {
    throw "In-game overlay requirement is missing: $requiredOverlayToken"
  }
}

$catalogGridStart = $catalogMarkup.IndexOf('<ListBox Grid.Row="1" ItemsSource="{Binding CatalogRows}"')
$catalogGridEnd = if ($catalogGridStart -ge 0) { $catalogMarkup.IndexOf("</ListBox>", $catalogGridStart) } else { -1 }
$catalogGridMarkup = if ($catalogGridStart -ge 0 -and $catalogGridEnd -gt $catalogGridStart) {
  $catalogMarkup.Substring($catalogGridStart, $catalogGridEnd - $catalogGridStart)
} else { "" }
if ([string]::IsNullOrWhiteSpace($catalogGridMarkup) -or
    $catalogGridMarkup -notmatch 'VirtualizingPanel.IsVirtualizing="True"' -or
    $catalogGridMarkup -notmatch 'VirtualizingPanel.VirtualizationMode="Recycling"' -or
    $catalogGridMarkup -notmatch 'ItemsSource="{Binding}"' -or
    $catalogGridMarkup -notmatch '<UniformGrid Columns="5"') {
  throw "Grid catalog must virtualize five-card rows instead of creating every mod card at once."
}

if ($main -notmatch 'ItemsSource="{Binding ModsView}"' -or
    $main -notmatch 'CatalogViewModeKey.*?Value="Grid"' -or
    $main -notmatch 'CatalogViewModeKey.*?Value="CompactList"' -or
    $main -notmatch 'VirtualizingPanel.IsVirtualizing="True"' -or
    $main -notmatch 'VirtualizingPanel.VirtualizationMode="Recycling"' -or
    $main -notmatch 'ScrollViewer.CanContentScroll="True"' -or
    $main -notmatch '<VirtualizingStackPanel\s*/>') {
  throw "Direct per-mod catalog cards and the virtualized compact list are required."
}

if ($main -match 'Width="344"' -or
    $main -notmatch 'HorizontalAlignment="Stretch"\s+HorizontalContentAlignment="Center"' -or
    $main -notmatch '<UniformGrid Columns="5"\s*/>' -or
    $viewModel -notmatch 'i \+= 5' -or
    $viewModel -notmatch 'var end = Math\.Min\(i \+ 5, filtered\.Count\)' -or
    $main -notmatch 'Padding="10,6"' -or
    $main -notmatch 'ModDetailsBannerHost' -or
    $main -notmatch 'ModDetailsVideoPreview_Click' -or
    $main -notmatch 'CategoryAccentBrush' -or
    $main -notmatch 'CategoryIconGeometry' -or
    $main -notmatch 'ImageCache\.Url' -or
    $main -notmatch 'CatalogSearchBox') {
  throw "Five-column catalog, category/banner preview or pinned search UI is missing."
}

if ($main -notmatch 'Height="32"' -or
    $main -notmatch 'ActiveDownloadName' -or
    $main -notmatch 'ActiveDownloadProgress' -or
    $main -notmatch 'ActiveDownloadStatus' -or
    $main -notmatch 'IsDownloadProgressIndeterminate' -or
    $viewModel -notmatch 'BeginDownloadTracking' -or
    $viewModel -notmatch 'EndDownloadTracking' -or
    $viewModel -notmatch 'PropertyChanged \+= TrackedDownload_PropertyChanged' -or
    $modService -notmatch 'Extracting archive' -or
    $modService -notmatch 'onDownloadStarted') {
  throw "Steam-style module download bar or live download/extraction tracking is missing."
}

if ($plugin -notmatch 'DrawOverlayFooter' -or
    $plugin -notmatch 'panelRect\.yMax - 28f' -or
    $plugin -notmatch '_footerStatusContent!\.text' -or
    $plugin -notmatch 'Пошук модів\.\.\.' -or
    $plugin -notmatch 'GUI\.GetNameOfFocusedControl' -or
    $plugin -notmatch 'TextClipping\.Clip') {
  throw "In-game overlay footer positioning, cached status content or mod-search placeholder is missing."
}

if ($plugin -notmatch 'private void LateUpdate\(' -or
    $plugin -notmatch 'Cursor\.visible = true' -or
    $plugin -notmatch 'Cursor\.lockState = CursorLockMode\.None' -or
    $plugin -notmatch 'GUILayout\.BeginScrollView' -or
    $plugin -notmatch '_contentScrollPos' -or
    $plugin -notmatch 'firstVisible' -or
    $plugin -notmatch 'lastVisible' -or
    $plugin -notmatch 'fixedWidth = 14f') {
  throw "In-game overlay cursor unlock, shared scrolling or virtualized list rendering is missing."
}

if ($mainWindowCode -notmatch 'DashboardTile_MouseDown' -or
    $mainWindowCode -notmatch 'MinimumHorizontalDragDistance' -or
    $mainWindowCode -notmatch 'MinimumVerticalDragDistance' -or
    $viewModel -notmatch 'Config\.AutoCheckForUpdates' -or
    $viewModel -notmatch 'No local saves found' -or
    $modService -notmatch 'using System\.Globalization;' -or
    $modService -notmatch 'Task<bool> BackupSavesAsync' -or
    $modService -notmatch 'steam_appid\.txt' -or
    $modService -notmatch 'steam://rungameid/1017180' -or
    $modService -notmatch 'InstallCompanionAsync' -or
    $modService -notmatch 'BackupDisabledPath' -or
    $modService -notmatch 'maxExpandedArchiveBytes' -or
    $modService -notmatch 'maxModDownloadBytes' -or
    $modService -notmatch 'libraryfolders\.vdf' -or
    $modService -notmatch 'Registry\.GetValue' -or
    $modService -notmatch '_companionInstallGate' -or
     $modService -notmatch 'CopyFileAtomicallyAsync\(source, destination, ct\)' -or
    $viewModel -notmatch 'RebuildDashboardTiles\(\)' -or
    $windowCode -notmatch 'nexusmods\.com' -or
    $windowCode -notmatch 'youtu\.be') {
  throw "Functional safety audit failed for dashboard drag/localization, Steam paths, companion deployment, external links or archive install."
}

$appConfig = Get-Content -Raw -Encoding UTF8 "Models/AppConfig.cs"
$imageCache = Get-Content -Raw -Encoding UTF8 "Services/ImageCacheService.cs"
$localizationService = Get-Content -Raw -Encoding UTF8 "Localization/LocalizationService.cs"
$horizonCorePreloaderProject = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Preloader/HorizonCore.Preloader.csproj"
$horizonCoreRuntimeProject = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/HorizonCore.Runtime.csproj"
$horizonCorePreloaderCode = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Preloader/Entrypoint.cs"
$horizonCoreRuntimeCode = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/HorizonCorePlugin.cs"
$horizonCoreLegacyCode = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/LegacyCompatibility.cs"
$legacyDatabaseBridge = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/LegacyTldDatabaseBridge.cs"

 if ($horizonCorePreloaderProject -notmatch '<TargetFramework>netstandard2.0</TargetFramework>' -or
   $horizonCorePreloaderProject -notmatch '<PackageReference Include="Mono\.Cecil" Version="0\.11\.5"' -or
     $horizonCorePreloaderCode -notmatch 'TargetDLLs' -or
     $horizonCorePreloaderCode -notmatch 'Mono\.Cecil' -or
     $horizonCorePreloaderCode -notmatch 'static void Patch\(ref AssemblyDefinition assembly\)' -or
     $horizonCorePreloaderCode -notmatch 'static void Initialize\(\)' -or
     $horizonCorePreloaderCode -notmatch 'static void Finish\(\)' -or
     $horizonCoreRuntimeProject -notmatch '<TargetFramework>netstandard2.0</TargetFramework>' -or
     $horizonCoreRuntimeCode -notmatch 'HorizonCoreHost' -or
     $horizonCoreRuntimeCode -notmatch 'HideFlags.None' -or
     $horizonCoreRuntimeCode -notmatch 'DontDestroyOnLoad' -or
     $horizonCoreRuntimeCode -notmatch 'HorizonMods.*plugins' -or
     $horizonCoreRuntimeCode -notmatch 'BepInEx.*plugins' -or
     $horizonCoreRuntimeCode -notmatch 'BaseUnityPlugin' -or
     $horizonCoreRuntimeCode -notmatch 'BepInDependency' -or
     $horizonCoreRuntimeCode -notmatch 'TLDLoader.Mod' -or
     $horizonCoreRuntimeCode -notmatch 'Assembly.Load\(translated\)' -or
     $horizonCoreLegacyCode -notmatch 'Mono.Cecil' -or
     $service -notmatch 'DeployHorizonCoreAsync' -or
     $service -notmatch 'BepInEx' -or
     $service -notmatch 'patchers' -or
     $service -notmatch 'HorizonCore\.Preloader\.dll' -or
     $service -notmatch 'DeployLegacyTldLoaderPayloadAsync' -or
     $horizonCoreRuntimeCode -notmatch 'TargetGameVersion' -or
     $horizonCoreRuntimeCode -notmatch 'EnsureBundledLegacyLoaderPayload' -or
     $service -notmatch 'HorizonMods' -or
     $service -notmatch 'plugins') {
   throw "HorizonCore preloader/runtime deployment, BepInEx compatibility or legacy bridge is incomplete."
 }

if ($horizonCoreRuntimeCode -notmatch 'SetupSettings' -or
    $horizonCoreRuntimeCode -notmatch 'DbLoadActions' -or
    $horizonCoreRuntimeCode -notmatch 'DispatchLegacyDatabaseLoadCallbacks' -or
    $horizonCoreRuntimeCode -notmatch 'dbLoad' -or
    $plugin -notmatch 'SetupSettings' -or
    $plugin -notmatch 'DbLoadActions' -or
    $plugin -notmatch 'DispatchEmbeddedLegacyDatabaseLoadCallbacks' -or
    $legacyDatabaseBridge -notmatch 'Assembly-CSharp' -or
    $legacyDatabaseBridge -notmatch 'itemdatabase' -or
    $legacyDatabaseBridge -notmatch 'graklap' -or
    $legacyDatabaseBridge -notmatch 'attachablescript' -or
    $companionProject -notmatch 'LegacyTldDatabaseBridge.cs') {
  throw "Classic TLDLoader SetupSettings/dbLoad lifecycle bridge or itemdatabase readiness gate is incomplete."
}

if ($modService -notmatch 'GetActiveLegacyTldLoaderEntryPoint' -or
    $modService -notmatch 'File\.Exists\(nativeEntryPoint\)' -or
    $modService -notmatch 'ReferencesAssembly\(assemblyCSharp, "TLDLoader", exactName: true\)' -or
    $modService -notmatch 'HorizonCore Engine active' -or
    $modService -match 'var hasTldLoader = HasLegacyTldModLoader\(gamePath\)') {
  throw "HorizonCore status must require a real version.dll or patched Assembly-CSharp entry point."
}

if ($modService -notmatch 'pluginAssemblies = manifest\.Files' -or
    $modService -notmatch 'Path\.GetExtension\(file\.RelativePath\)\.Equals\("\.dll"' -or
    $modService -notmatch 'File\.Move\(path\.Active, path\.Disabled\)' -or
    $modService -notmatch 'File\.Move\(path\.Disabled, path\.Active\)' -or
    $modService -notmatch 'GetArchivePackageFolderName' -or
    $modService -notmatch 'ExtractToFile\(target, true\)') {
  throw "Archive extraction must preserve all files while toggling plugin DLLs only."
}

if ($viewModel -notmatch 'InstallPath = mod\.InstallPath' -or
    $viewModel -notmatch 'IsEnabled = mod\.IsEnabled' -or
    $viewModel -notmatch 'RememberInstalledMod\(mod\)' -or
    $appConfig -notmatch 'public string InstallPath' -or
    $appConfig -notmatch 'public bool IsEnabled') {
  throw "Installed mod path and enable-state metadata must be persisted in config.json."
}

if ($windowCode -notmatch 'mod\.IsEnabled = true' -or
    $windowCode -notmatch 'mod\.IsEnabled = false' -or
    $windowCode -notmatch 'ToggleModCommand\.Execute\(mod\)' -or
    $plugin -notmatch 'File\.Move\(enabledPath, disabledPath\)' -or
    $plugin -notmatch 'File\.Move\(disabledPath, enabledPath\)' -or
    $plugin -notmatch 'Зміни набудуть чинності після перезапуску гри') {
  throw "WPF and in-game mod toggles must rename files and refresh the visible state."
}

if ($plugin -notmatch 'Chainloader\.DependencyErrors' -or
    $plugin -notmatch '\[Error' -or
    $plugin -notmatch 'LogOutput\.log') {
  throw "BepInEx dependency/load failures must be inspected for startup notifications."
}

if ($appCode -match 'Interlocked\.Exchange\(ref _crashDialogShown, 1\)' -or
    $appCode -notmatch 'ShowEmergencyRecoveryAsync\(ex\)' -or
    $imageCache -notmatch 'MaxCachedImageBytes' -or
    $imageCache -notmatch 'Guid\.NewGuid\(\).*tmp' -or
    $windowCode -notmatch '_detailsCts\?\.Cancel\(\)') {
  throw "Crash recovery, bounded image caching or window cancellation regression detected."
}

 if ($workflow -notmatch 'dotnet build HorizonCore/HorizonCore.Preloader/HorizonCore.Preloader.csproj --configuration Release --no-restore -warnaserror' -or
     $workflow -notmatch 'dotnet build HorizonCore/HorizonCore.Runtime/HorizonCore.Runtime.csproj --configuration Release --no-restore -warnaserror' -or
     $workflow -notmatch 'dotnet build HorizonInGameMenu/HorizonInGameMenu.csproj --configuration Release --no-restore -warnaserror' -or
     $workflow -notmatch 'dotnet build HorizonLoader.csproj --configuration Release --no-restore -warnaserror') {
   throw "All four projects must compile with compiler warnings treated as errors."
 }

if ($project -notmatch 'HorizonCore\\HorizonCore\.Runtime\\bin\\\$\(Configuration\)\\netstandard2\.0\\HorizonCore\.Runtime\.dll' -or
    $project -notmatch 'CopyRuntimeAssetsToPublish' -or
    $updateService -notmatch 'HorizonCore\.Runtime\.dll') {
  throw "Launcher output and updater must carry HorizonCore.Runtime.dll beside HorizonLoader.exe."
}

if ($workflow -notmatch 'publish/HorizonCore\.Runtime\.dll' -or
    $workflow -notmatch 'publish/HorizonInGameMenu\.dll' -or
    $workflow -notmatch 'publish/HorizonCore/HorizonCore\.Runtime\.dll') {
  throw "The release payload must contain HorizonCore.Runtime.dll beside HorizonLoader.exe and in HorizonCore."
}

if ($service -notmatch 'Runtime/HorizonCore\.Runtime\.dll' -or
    $service -notmatch 'Plugins/HorizonCore\.Runtime\.dll' -or
    $service -notmatch 'BepInEx/plugins/HorizonCore\.Runtime\.dll' -or
    $service -notmatch 'BepInEx/plugins/HorizonLoader/HorizonCore\.Runtime\.dll' -or
    $service -notmatch 'Runtime/HorizonInGameMenu\.dll' -or
    $service -notmatch 'Plugins/HorizonInGameMenu\.dll' -or
    $service -notmatch 'BepInEx/plugins/HorizonInGameMenu\.dll' -or
    $service -notmatch 'FilesHaveSameSha256' -or
    $service -notmatch 'IOException' -or
    $service -notmatch 'keeping the existing working copy and continuing') {
  throw "Launcher DLL discovery/copy must cover alternate runtime/plugin layouts and tolerate locked working copies."
}

if ($workflow -notmatch 'publish/HorizonCore/HorizonCore\.Runtime\.dll' -or
    $workflow -notmatch 'publish/HorizonInGameMenu\.dll' -or
    $workflow -notmatch 'Verify published files') {
  throw "Release publishing must bundle and verify HorizonCore.Runtime.dll and HorizonInGameMenu.dll."
}

if ($viewModel -notmatch 'GetImageAsync\(string url, int decodePixelWidth = 360' -or
    $windowCode -notmatch 'GetImageAsync\(url, 720, ct\)') {
  throw "Catalog covers must default to 360 px while detailed gallery screenshots may decode at 720 px."
}

if ($imageCache -notmatch 'MaxMemoryEntries = 60' -or
    $imageCache -notmatch 'MaxMemoryBytes = 32L? ?\*? ?1024L? ?\*? ?1024L?' -or
    $imageCache -notmatch '_downloadSemaphore = new\(4, 4\)' -or
    $imageCache -notmatch 'BitmapCacheOption\.OnLoad' -or
    $imageCache -notmatch 'DecodePixelWidth = decodePixelWidth' -or
    $imageCache -notmatch '\.Freeze\(\)' -or
    $imageCache -notmatch 'CleanupExpiredCacheFilesAsync' -or
    $imageCache -notmatch 'TimeSpan' -or
    $viewModel -notmatch 'TimeSpan\.FromMilliseconds\(250\)' -or
    $viewModel -notmatch '_catalogSearchDebounceTimer\.Start\(\)' -or
    $viewModel -notmatch 'LoadConfigAsync\(_shutdown\.Token\)' -or
    $modService -notmatch 'Task\.Run\(LoadConfig, cancellationToken\)' -or
    $viewModel -notmatch '_configLoadTask\.WaitAsync' -or
    $windowCode -notmatch 'ContentRendered \+=' -or
    $windowCode -notmatch 'AnimateWindowContentEntry\(\)' -or
    $main -notmatch 'VirtualizingPanel\.ScrollUnit="Pixel"' -or
    $main -notmatch 'VirtualizingPanel\.VirtualizationMode="Recycling"') {
  throw "Image LRU/concurrency/decode limits, search debounce, async config startup or list virtualization are incomplete."
}

if ($main -notmatch 'CaptionHeight="36"' -or
    $main -notmatch 'ResizeBorderThickness="7"' -or
    $main -notmatch 'GlassFrameThickness="0"' -or
    $main -notmatch 'x:Name="MainWindowContentScale"' -or
    $windowCode -notmatch 'protected override void OnSourceInitialized' -or
    $windowCode -notmatch 'WsPopup' -or
    $windowCode -notmatch 'style & ~WsPopup' -or
    $windowCode -notmatch 'WsCaption' -or
    $windowCode -notmatch 'WsThickFrame' -or
    $windowCode -notmatch 'WsMinimizeBox' -or
    $windowCode -notmatch 'WsMaximizeBox' -or
    $windowCode -notmatch 'GetWindowLongPtrCompat' -or
    $windowCode -notmatch 'SetWindowLongPtrCompat' -or
    $windowCode -notmatch 'DwmSetWindowAttribute' -or
    $windowCode -notmatch 'TimeSpan\.FromMilliseconds\(160\)') {
  throw "Native Windows minimize/maximize/snap chrome or 160 ms window reveal animation is incomplete."
}

if ($windowCode -notmatch 'UpdateEcoMode\(\)' -or
    $windowCode -notmatch '_liveBackgroundStoryboard\?\.Pause\(this\)' -or
    $windowCode -notmatch 'CustomWallpaperVideo\.Pause\(\)' -or
    $windowCode -notmatch 'GC\.Collect\(2, GCCollectionMode\.Optimized\)' -or
    $windowCode -notmatch 'SetProcessWorkingSetSize' -or
    $windowCode -notmatch '_gameProcessTimer\.Interval = TimeSpan\.FromSeconds\(5\)' -or
    $viewModel -notmatch 'CleanupExpiredCacheFilesAsync' -or
    $viewModel -notmatch 'TimeSpan\.FromDays\(14\)' -or
    $windowCode -notmatch 'RefreshSettingsStorageOverviewAsync' -or
    $windowCode -notmatch 'RefreshSettingsInstalledModFilesAsync') {
  throw "Eco/idle mode, process working-set trim, 14-day cache cleanup or async settings scans are incomplete."
}

if (-not $imageCache.Contains('MaxMemoryEntries = 60') -or
    -not $imageCache.Contains('MaxMemoryBytes = 32L * 1024L * 1024L') -or
    -not $imageCache.Contains('_downloadSemaphore = new(4, 4)') -or
    -not $imageCache.Contains('isExpired = info.LastWriteTimeUtc < cutoffUtc')) {
  throw "Image cache must keep at most 60/32 MB LRU entries, limit to four transfers and clean only expired/corrupt files."
}

if ($appCode -match 'Task\.WhenAll\(initialization' -or
    $appCode -match 'InitializeBeforeDisplayAsync\(\)' -or
    $appCode -notmatch 'window\.Show\(\)' -or
    $appCode -notmatch 'await Task\.Yield\(\)' -or
    $windowCode -notmatch 'await InitializeBeforeDisplayAsync\(\)' -or
    $windowCode -notmatch 'private async Task LoadCustomWallpaperAsync') {
  throw "Application startup must show the window first and defer initialization after ContentRendered."
}

if ($main -match 'SelectedValue="\{Binding Config\.TargetGameVersion' -or
    $main -match 'Гілка гри / Engine branch' -or
    $main -match 'ComboBoxItem Tag="2023 Legacy"' -or
    $main -notmatch 'SettingsPanelGame' -or
    $main -notmatch 'InstalledGameBranchText' -or
    $viewModel -notmatch 'DetectConfiguredGameBranchAsync' -or
    $viewModel -notmatch 'nameof\(AppConfig\.GamePath\)' -or
    $viewModel -notmatch 'DetectInstalledGameBranch\(gamePath\)' -or
    $viewModel -notmatch 'Config\.TargetGameVersion = !string\.IsNullOrWhiteSpace\(detected\)' -or
    $viewModel -notmatch 'TimeSpan\.FromMilliseconds\(350\)') {
  throw "Game branch must be detected automatically from the selected game folder and rendered only as an information badge."
}

if ($main -notmatch 'MouseLeftButtonUp="ColorShadeSurface_MouseLeftButtonUp"' -or
    $main -notmatch 'MouseLeftButtonDown="HueSpectrumSlider_MouseLeftButtonDown"' -or
    $main -notmatch 'MouseMove="HueSpectrumSlider_MouseMove"' -or
    $main -notmatch 'MouseLeftButtonUp="HueSpectrumSlider_MouseLeftButtonUp"' -or
    $main -notmatch 'TextWrapping="Wrap" TextTrimming="None"' -or
    $windowCode -notmatch 'surface\.CaptureMouse\(\)' -or
    $windowCode -notmatch 'slider\.CaptureMouse\(\)' -or
    $windowCode -notmatch '_isDraggingColorShade' -or
    $windowCode -notmatch '_isDraggingHueSpectrum' -or
    $windowCode -notmatch 'ReleaseMouseCapture\(\)' -or
    $windowCode -notmatch 'CommitPickedColor\(\)') {
  throw "HSV saturation/value and hue controls must support captured mouse dragging and update the selected accent live."
}

$detailsMediaStart = $windowCode.IndexOf('private async Task PopulateDetailsMediaAsync')
$detailsMediaEnd = $windowCode.IndexOf('private void AddDetailsImage', $detailsMediaStart)
$detailsMediaCode = if ($detailsMediaStart -ge 0 -and $detailsMediaEnd -gt $detailsMediaStart) {
  $windowCode.Substring($detailsMediaStart, $detailsMediaEnd - $detailsMediaStart)
} else { "" }

if ($main -notmatch 'ModDetailsScreenshotsScroll' -or
    $main -notmatch 'StackPanel x:Name="ModDetailsScreenshotsPanel" Orientation="Horizontal"' -or
    $windowCode -notmatch 'Stretch = Stretch\.UniformToFill' -or
    $detailsMediaCode -match '\.Take\(12\)' -or
    $main -notmatch 'Натисніть на фото, щоб відкрити на весь екран' -or
    $main -notmatch 'x:Name="LightboxImage".*Stretch="Uniform"' -or
    $main -notmatch 'LightboxPrevious_Click' -or
    $main -notmatch 'LightboxNext_Click' -or
    $main -notmatch 'LightboxClose_Click' -or
    $main -notmatch 'Lightbox_BackgroundMouseLeftButtonDown' -or
    $windowCode -notmatch '_detailsGalleryImages' -or
    $windowCode -notmatch 'NavigateLightbox\(' -or
    $windowCode -notmatch 'e\.Key == Key\.Escape') {
  throw "Every mod screenshot must render in the horizontal gallery with fullscreen image navigation and close actions."
}

if ($localizationService -notmatch 'TranslationCache\.Clear\(\)' -or
    $localizationService -notmatch 'SetCurrentLanguage\(' -or
    $localizationService -notmatch 'TranslationCache\.TryGetValue' -or
    $localizationService -notmatch 'Click a photo to view it full screen' -or
    $viewModel -notmatch 'public void RefreshAllLocalizedTexts\(' -or
    $viewModel -notmatch 'OnPropertyChanged\(string\.Empty\)' -or
    $windowCode -notmatch 'private void RefreshAllLocalizedTexts\(' -or
    $windowCode -notmatch 'A delayed cache read must never replace a newer user selection' -or
    $windowCode -notmatch 'RefreshAllLocalizedTexts\(\);') {
  throw "Language changes must invalidate the translation cache and refresh the full WPF visual tree and ViewModel bindings."
}

if ($main -notmatch 'PreviewMouseWheel="MainWindow_PreviewMouseWheel"' -or
    $main -notmatch 'x:Name="SettingsContentScroll"[\s\S]{0,260}VirtualizingPanel\.ScrollUnit="Pixel"' -or
    $main -notmatch 'VirtualizingPanel\.ScrollUnit="Pixel"' -or
    $windowCode -notmatch 'CompositionTarget\.Rendering \+= SmoothScroll_Rendering' -or
    $windowCode -notmatch 'ScrollToVerticalOffset\(' -or
    $windowCode -notmatch 'FindVisualParent<Viewport3D>' -or
    $app -notmatch 'x:Name="PART_LineUpButton"[\s\S]{0,300}Opacity="0"[\s\S]{0,120}Focusable="False"' -or
    $app -notmatch 'x:Name="PART_LineDownButton"[\s\S]{0,300}Opacity="0"[\s\S]{0,120}Focusable="False"' -or
    $app -notmatch 'PageUpCommand[\s\S]{0,350}Opacity="0"[\s\S]{0,120}Focusable="False"' -or
    $app -notmatch 'PageDownCommand[\s\S]{0,350}Opacity="0"[\s\S]{0,120}Focusable="False"' -or
    $app -notmatch 'Opacity="0" Focusable="False"' -or
    $app -notmatch 'CornerRadius="4" Background="#334155"' -or
    $app -notmatch 'Value="#475569"' -or
    $main -notmatch 'VirtualizingPanel\.ScrollUnit="Pixel"') {
  throw "Smooth inertia scrolling and transparent scrollbar page buttons with a dark thumb are incomplete."
}


$catalogCardTemplate = [regex]::Match(
  $main,
  '(?s)<DataTemplate x:Key="ModCardTemplate">.*?</DataTemplate>'
).Value
$catalogInstallButton = [regex]::Match(
  $catalogCardTemplate,
  '<Button(?=[^>]*Content="{Binding DownloadButtonText}")[^>]*/>'
)
$catalogDetailsButton = [regex]::Match(
  $catalogCardTemplate,
  '<Button(?=[^>]*DataContext\.DetailsButtonText)[^>]*/>'
)
if ([string]::IsNullOrWhiteSpace($catalogCardTemplate) -or
    -not $catalogInstallButton.Success -or
    -not $catalogDetailsButton.Success -or
    $catalogInstallButton.Value -notmatch 'HorizontalAlignment="Stretch"' -or
    $catalogDetailsButton.Value -notmatch 'HorizontalAlignment="Stretch"' -or
    $catalogCardTemplate -notmatch '<Grid Grid.Row="2"[^>]*HorizontalAlignment="Stretch"[^>]*VerticalAlignment="Stretch"' -or
    $catalogCardTemplate -notmatch '<Button Grid.Row="2"[^>]*HorizontalAlignment="Stretch"' -or
    $catalogCardTemplate -notmatch '<Button Grid.Row="3"[^>]*HorizontalAlignment="Stretch"' -or
    $main -notmatch '<ItemsControl ItemsSource="{Binding}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Stretch">' -or
    $main -notmatch '<ContentControl Content="{Binding}" ContentTemplate="{StaticResource ModCardTemplate}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Stretch" VerticalContentAlignment="Stretch" MinWidth="0"/>') {
  throw "Catalog install/details actions and their ItemsControl presenters must stretch across the complete mod card."
}

$navigationDragHandle = [regex]::Match(
  $main,
  '(?s)<Button x:Name="NavigationDragHandle".*?</Button>'
).Value
if ([string]::IsNullOrWhiteSpace($navigationDragHandle) -or
    $navigationDragHandle -notmatch 'Background="#1E293B"' -or
    $navigationDragHandle -notmatch 'Cursor="SizeAll"' -or
    $navigationDragHandle -notmatch 'shell:WindowChrome\.IsHitTestVisibleInChrome="True"' -or
    $navigationDragHandle -notmatch 'PreviewMouseLeftButtonDown="NavigationDragHandle_MouseLeftButtonDown"' -or
    $navigationDragHandle -notmatch 'PreviewMouseMove="NavigationDragHandle_MouseMove"' -or
    $navigationDragHandle -notmatch 'PreviewMouseLeftButtonUp="NavigationDragHandle_MouseLeftButtonUp"' -or
    $windowCode -notmatch 'Position: "Left"' -or
    $windowCode -notmatch 'Position: "Right"' -or
    $windowCode -notmatch 'Position: "Top"' -or
    $windowCode -notmatch 'Position: "Bottom"' -or
    $windowCode -notmatch 'handle\.CaptureMouse\(\)' -or
    $windowCode -notmatch 'private void FinishNavigationDrag') {
  throw "The navigation grip must be a visible WindowChrome hit target and support captured four-edge docking."
}

if ($main -notmatch 'Text="LIVE PREVIEW"' -or
    $main -notmatch 'x:Name="AppearancePreviewThemeText"' -or
    $main -notmatch 'x:Name="AppearancePreviewDockText"' -or
    $main -notmatch 'x:Name="AppearancePreviewThemeBadge"' -or
    $main -notmatch 'x:Name="AppearancePreviewDockBadge"' -or
    $main -notmatch 'x:Name="AppearancePreviewLayout" Height="118"' -or
    $windowCode -notmatch 'AppearancePreviewThemeText\.Text\s*=' -or
    $windowCode -notmatch 'AppearancePreviewDockText\.Text\s*=' -or
    $windowCode -notmatch 'AppearancePreviewSidebar\.Width = 54d' -or
    $windowCode -notmatch 'AppearancePreviewSidebar\.Height = 30d' -or
    $windowCode -notmatch 'ApplyAppearancePreviewLayout\(\)') {
  throw "The compact LIVE PREVIEW must reflect current theme, accent and all four navigation positions."
}

$centeredColorInfo = [regex]::Match(
  $main,
  '(?s)<StackPanel Grid\.Column="1" Margin="10,0,10,0" Width="180".*?</StackPanel>'
).Value
if ([string]::IsNullOrWhiteSpace($centeredColorInfo) -or
    $centeredColorInfo -notmatch 'x:Name="ColorPickerTargetText"[^>]*TextAlignment="Center"[^>]*HorizontalAlignment="Stretch"' -or
    $centeredColorInfo -notmatch 'x:Name="ColorPickerCurrentPreview"[^>]*HorizontalAlignment="Center"') {
  throw "HEX 1/HEX 2 and the selected color sample must remain centered beside the HSV palette."
}

Write-Host "Static audit passed."

$workflow = Get-Content -Raw -Encoding UTF8 ".github/workflows/build.yml"

$catalogStart = $main.IndexOf("<!-- CATALOG -->")
$catalogEnd = $main.IndexOf("<!-- INSTALLED -->", $catalogStart)
$catalogMarkup = if ($catalogStart -ge 0 -and $catalogEnd -gt $catalogStart) {
  $main.Substring($catalogStart, $catalogEnd - $catalogStart)
} else {
  ""
}
$catalogFilterStart = $catalogMarkup.IndexOf('<Border Grid.Column="0" MinWidth="230"')
$catalogResultsStart = $catalogMarkup.IndexOf('<Grid Grid.Column="1"', $catalogFilterStart)
$catalogFilterMarkup = if ($catalogFilterStart -ge 0 -and $catalogResultsStart -gt $catalogFilterStart) {
  $catalogMarkup.Substring($catalogFilterStart, $catalogResultsStart - $catalogFilterStart)
} else {
  ""
}
$catalogResultsMarkup = if ($catalogResultsStart -ge 0) {
  $catalogMarkup.Substring($catalogResultsStart)
} else {
  ""
}
if ([string]::IsNullOrWhiteSpace($catalogMarkup) -or
    [string]::IsNullOrWhiteSpace($catalogFilterMarkup) -or
    $catalogMarkup -notmatch '<ColumnDefinition Width="230" MinWidth="230"/>\s*<ColumnDefinition Width="\*"/>' -or
    $catalogFilterMarkup -notmatch 'SelectedCategory' -or
    $catalogFilterMarkup -notmatch 'SelectCategoryCommand' -or
    $catalogFilterMarkup -notmatch 'SelectedGameVersion' -or
    $catalogFilterMarkup -notmatch 'SelectGameVersionCommand' -or
    $catalogFilterMarkup -notmatch 'CatalogStatusFilter' -or
    $catalogFilterMarkup -notmatch 'SelectCatalogStatusCommand' -or
    $catalogFilterMarkup -notmatch 'CatalogSortOptions' -or
    $catalogFilterMarkup -notmatch 'CatalogViewModes' -or
    $catalogFilterMarkup -notmatch 'Background="{DynamicResource CardBackgroundBrush}"' -or
    $catalogFilterMarkup -notmatch 'BorderBrush="{DynamicResource BorderSubtleBrush}"' -or
    $catalogFilterMarkup -notmatch 'Margin="12,0,12,0"' -or
    $catalogFilterMarkup -notmatch 'Tag="loc:Categories"' -or
    $catalogFilterMarkup -notmatch 'Tag="loc:GameBuild"' -or
    $catalogResultsMarkup -notmatch 'x:Name="CatalogSearchBox"' -or
    $catalogResultsMarkup -notmatch '<ListBox Grid.Row="1"' -or
    $main -match '<!-- RIGHT FILTERS -->') {
  throw "Catalog must have a 230px localized filter sidebar and a separate searchable, virtualized results column."
}

if ($main -notmatch 'x:Name="WallpaperBackgroundLayer"' -or
    $main -notmatch 'x:Name="CustomWallpaperVideo"' -or
    $main -notmatch 'LoadedBehavior="Manual"' -or
    $main -notmatch 'UnloadedBehavior="Manual"' -or
    $main -notmatch 'Stretch="UniformToFill"' -or
    $main -notmatch 'IsMuted="True"' -or
    $main -notmatch 'MediaEnded="CustomWallpaperVideo_MediaEnded"' -or
    $appConfig -notmatch 'CustomBackgroundPath' -or
    $appConfig -notmatch 'BackgroundMediaOpacity' -or
    $appConfig -notmatch 'CardBackdropOpacity' -or
    $windowCode -notmatch 'CustomWallpaperVideo\.Position = TimeSpan\.Zero' -or
    $windowCode -notmatch 'IsVisibleChanged' -or
    $windowCode -notmatch 'WindowState != WindowState\.Minimized' -or
    $windowCode -notmatch 'Process\.GetProcessesByName\("TheLongDrive"\)') {
  throw "Custom video/image wallpaper persistence, looping and pause/resume behavior is incomplete."
}

if ($main -notmatch 'Value="#334155"' -or
    $main -notmatch 'Value="#94A3B8"' -or
    $main -notmatch 'Value="{DynamicResource AccentBrush}"') {
  throw "ToggleSwitch must use muted slate colors when off and the active accent brush when on."
}

if (-not (Test-Path "Services/IntegrityCheckService.cs") -or
    $integrityService -notmatch 'VerifyAndRepairAsync' -or
    $integrityService -notmatch 'ComputeSha256Async' -or
    $integrityService -notmatch 'RestoreLauncherPayloadFromLatestReleaseAsync' -or
    $integrityService -notmatch 'BepInEx.Backend.zip' -or
    $integrityService -notmatch 'EnsureLegacyDependenciesAsync' -or
    $integrityService -notmatch 'HorizonInGameMenu.dll') {
  throw "IntegrityCheckService is missing core/repair/release/dependency verification."
}

if ($main -notmatch 'IntegrityResults' -or
    $main -notmatch 'VerifyIntegrityCommand' -or
    $main -notmatch 'IntegrityCheckTitleText' -or
    $viewModel -notmatch 'VerifyIntegrity' -or
    $viewModel -notmatch 'IntegrityCheckService') {
  throw "The Settings integrity verification UI/command is missing."
}


$catalogItems = Get-Content -Raw -Encoding UTF8 "catalog.json" | ConvertFrom-Json
if ($catalogItems.Count -lt 112) {
  throw "The root catalog.json must contain at least 112 mod records."
}
$legacyMultiTool = $catalogItems | Where-Object { $_.id -eq "m-ultitool-2023-legacy" }
if ($null -eq $legacyMultiTool -or
    $legacyMultiTool.supportedGameVersion -ne "2023 Legacy" -or
    $legacyMultiTool.fileName -ne "SpawnerTLD.dll" -or
    [long]$legacyMultiTool.fileSize -ne 39424) {
  throw "The 2023 Legacy M-ultiTool/SpawnerTLD catalog entry is missing or incorrect."
}

$currentMultiTool = $catalogItems | Where-Object { $_.id -eq "m-ultitool-2024-test" }
if ($null -eq $currentMultiTool -or
    $currentMultiTool.supportedGameVersion -ne "V2024.11.26b_test" -or
    $currentMultiTool.version -ne "v4.0.1") {
  throw "The current M-ultiTool 2024 Test record is missing or incorrect."
}

$currentTagged = @($catalogItems | Where-Object {
  $_.supportedGameVersion -eq "V2024.11.26b_test"
})
$currentIds = @($currentTagged | ForEach-Object { $_.id })
if ($currentTagged.Count -ne 1 -or
    $currentIds -notcontains "m-ultitool-2024-test") {
  throw "V2024.11.26b_test must contain only M-ultiTool 2024 Test in the visible catalog."
}

$hiddenLoader = $catalogItems | Where-Object {
  $_.id -eq "bepinex5" -or $_.name -eq "BepInEx 5 Base Loader"
}
if ($null -ne $hiddenLoader) {
  throw "BepInEx 5 must remain an internal HorizonCore dependency and must not appear in catalog.json."
}

if (-not (Test-Path "mods_mirror/m-ultitool-2023-legacy/SpawnerTLD.dll") -or
    (Get-Item "mods_mirror/m-ultitool-2023-legacy/SpawnerTLD.dll").Length -ne 39424) {
  throw "The first-party 2023 Legacy SpawnerTLD DLL mirror is missing or has the wrong size."
}

foreach ($catalogItem in $catalogItems) {
  if ([string]::IsNullOrWhiteSpace($catalogItem.id) -or
      [string]::IsNullOrWhiteSpace($catalogItem.name) -or
      [string]::IsNullOrWhiteSpace($catalogItem.downloadUrl) -or
      [long]$catalogItem.fileSize -le 0 -or
      $catalogItem.downloadUrl -notmatch '^https://raw\.githubusercontent\.com/m11735394-beep/HorizonLoader/main/mods_mirror/.+\.(dll|zip)$') {
    throw "catalog.json contains an incomplete or unverified first-party mod record: $($catalogItem.id)"
  }
}

if ($service -notmatch 'PropertyNameCaseInsensitive\s*=\s*true' -or
    $service -notmatch 'TryLoadBundledCatalogAsync' -or
    $service -notmatch 'DeserializeCatalogItems' -or
    $service -notmatch 'MergeCatalogItems\(catalog, bundledCatalog' -or
    $project -notmatch '<Content Include="catalog\.json" CopyToOutputDirectory="PreserveNewest"\s*/>' -or
    $project -notmatch 'CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory>' -or
    $viewModel -notmatch 'RefreshCatalogAsync' -or
    $main -notmatch 'RefreshCatalogCommand' -or
    $main -notmatch 'Foreground="#F3F4F6"') {
  throw "Catalog case-insensitive parsing, offline bundled fallback, publish copy or readable refresh button is missing."
}

if ($launcherService -notmatch 'BepInExDoorstopTargetAssembly' -or
    $launcherService -notmatch 'target_assembly' -or
    $launcherService -notmatch 'targetAssembly=' -or
    $launcherService -notmatch 'UnityDoorstop' -or
    $launcherService -notmatch 'EnsureBepInExDoorstopConfig' -or
    $launcherService -notmatch 'IsValidBepInExDoorstopConfig' -or
    $launcherService -notmatch 'TargetAssemblyRegex' -or
    $integrityService -notmatch 'RequiresExtractedDll' -or
    $integrityService -notmatch 'LegacyZipModsThatRequireExtractedDll' -or
    $integrityService -notmatch 'BepInEx' -or
    $integrityService -notmatch 'patchers' -or
    $integrityService -notmatch 'HorizonCore.Preloader.dll') {
  throw "Doorstop normalization or extracted-DLL integrity repair is incomplete."
}

if ($service -notmatch 'BepInEx\.Preloader\.dll' -or
    $service -notmatch 'BepInEx\.dll' -or
    $service -notmatch 'doorstop_config\.ini' -or
    $service -notmatch 'HasBepInExInstallation\(gamePath\)' -or
    $service -notmatch 'EnsureBepInExInstallationAsync' -or
    $service -notmatch 'IsProtectedBepInExCoreArchiveFile' -or
    $service -notmatch 'IsProtectedBepInExCoreFile' -or
    $service -notmatch 'HasBepInExInstallation\(fullGamePath\)' -or
    $service -notmatch 'await EnsureBepInExInstallationAsync\(' -or
    $service -notmatch 'HasBepInExInstallation\(gamePath\)\)' -or
    $service -notmatch 'HorizonCoreBackendArchiveName' -or
    $service -notmatch 'InstallHorizonCoreEngineAsync') {
  throw "HorizonCore system engine deployment, internal runtime integrity or automatic backend repair is incomplete."
}

$bepInExArchivePath = "mods_mirror/bepinex5/BepInEx_win_x64_5.4.23.2.zip"
if (-not (Test-Path $bepInExArchivePath)) {
  throw "The verified BepInEx 5 x64 package is missing from mods_mirror."
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$bepInExArchive = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path $bepInExArchivePath))
try {
  $bepInExEntries = @($bepInExArchive.Entries | ForEach-Object { $_.FullName.Replace('\\', '/') })
  $hasBepInExCore = @($bepInExEntries | Where-Object {
    $_ -match '(^|/)BepInEx/core/(BepInEx\.Preloader|BepInEx)\.dll$'
  }).Count -gt 0
  $hasWinHttp = @($bepInExEntries | Where-Object {
    $_ -match '(^|/)winhttp\.dll$'
  }).Count -gt 0
  $hasDoorstopConfig = @($bepInExEntries | Where-Object {
    $_ -match '(^|/)doorstop_config\.ini$'
  }).Count -gt 0
  if (-not $hasBepInExCore -or -not $hasWinHttp -or -not $hasDoorstopConfig) {
    throw "The BepInEx 5 ZIP must contain BepInEx/core, winhttp.dll and doorstop_config.ini."
  }
}
finally {
  $bepInExArchive.Dispose()
}

if ($windowCode -notmatch 'ContentRendered' -or
    $windowCode -notmatch '_startupInitializationStarted' -or
    $windowCode -notmatch 'InitializeBeforeDisplayAsync' -or
    $windowCode -match 'Loaded\s*\+=\s*async') {
  throw "Main window must share deferred startup initialization with the splash screen."
}

if ($appCode -notmatch 'window\.Show\(\)' -or
    $appCode -notmatch 'await Task\.Yield\(\)' -or
    $appCode -match 'Task\.WhenAll\(initialization' -or
    $appCode -match 'TimeSpan\.FromMilliseconds\(1200\)' -or
    $windowCode -notmatch 'ContentRendered \+=' -or
    $windowCode -notmatch 'AnimateWindowContentEntry\(\)' -or
    $windowCode -notmatch 'TimeSpan\.FromMilliseconds\(160\)') {
  throw "The main window must be shown immediately, then initialized after ContentRendered with a 160 ms reveal animation."
}

if ($viewModel -notmatch 'LoadCatalogCacheAsync' -or
    $viewModel -notmatch 'RefreshCatalogInBackgroundAsync' -or
    $viewModel -notmatch 'Task\.Run\(' -or
    $viewModel -notmatch 'RefreshCacheSizeInBackgroundAsync') {
  throw "Cached first paint and deferred background initialization are missing."
}

if ($main -notmatch '<Grid x:Name="MainHeader" Grid.Row="0" Height="36"' -or
    $main -notmatch '(?s)<Grid x:Name="NavigationWorkingArea" Grid.Row="1".*?<Grid.ColumnDefinitions>\s*<ColumnDefinition Width="Auto"/>\s*<ColumnDefinition Width="\*"/>\s*<ColumnDefinition Width="Auto"/>\s*</Grid.ColumnDefinitions>\s*<Grid.RowDefinitions>\s*<RowDefinition Height="Auto"/>\s*<RowDefinition Height="\*"/>\s*<RowDefinition Height="Auto"/>' -or
    $main -notmatch 'x:Name="MainContentHost" Grid.Column="1" Grid.Row="1"' -or
    $main -notmatch 'PreviewMouseLeftButtonDown="NavigationDragHandle_MouseLeftButtonDown"' -or
    $main -notmatch 'PreviewMouseMove="NavigationDragHandle_MouseMove"' -or
    $main -notmatch 'PreviewMouseLeftButtonUp="NavigationDragHandle_MouseLeftButtonUp"' -or
    $main -notmatch 'MinWidth="32" MinHeight="32" Width="32" Height="32"' -or
    $windowCode -notmatch 'handle\.CaptureMouse\(\)' -or
    $windowCode -notmatch 'NavigationDragHandle\.ReleaseMouseCapture\(\)' -or
    $windowCode -notmatch 'Grid\.SetColumn\(MainSidebar, horizontal\s*\?\s*1\s*:\s*vm\.Config\.NavigationPosition == "Right" \? 2 : 0\)' -or
    $windowCode -notmatch 'Grid\.SetRow\(MainSidebar, vm\.Config\.NavigationPosition switch' -or
    $windowCode -notmatch 'GetDockZoneAt\(' -or
    $windowCode -notmatch 'vm\.Config\.NavigationPosition = _activeDockZone' -or
    $windowCode -notmatch 'vm\.Config\.NavigationStyle = "Docked"' -or
    $windowCode -notmatch 'private void FinishNavigationDrag' -or
    $viewModel -notmatch 'NavigationStyleSchemaVersion < 1' -or
    $appConfig -notmatch 'NavigationStyleSchemaVersion') {
  throw "Header/work-area separation, non-overlapping navigation docking, mouse capture or Docked profile migration is incomplete."
}

foreach ($requiredPublishSetting in @(
  '<PublishReadyToRun>true</PublishReadyToRun>',
  '<TieredCompilation>true</TieredCompilation>',
  '<EnableCompressionInSingleFile>false</EnableCompressionInSingleFile>'
)) {
  if ($project -notmatch [regex]::Escape($requiredPublishSetting)) {
    throw "Fast startup publish setting is missing: $requiredPublishSetting"
  }
}

if ($app -notmatch 'x:Key="CardBackgroundBrush"' -or
    $app -notmatch 'x:Key="PanelBackgroundBrush"' -or
    $app -notmatch 'x:Key="PrimaryTextBrush"' -or
    $app -notmatch 'x:Key="SecondaryTextBrush"' -or
    $app -notmatch 'x:Key="BorderSubtleBrush"' -or
    -not $windowCode.Contains('SetThemeBrushResource("CardBackgroundBrush"') -or
    -not $windowCode.Contains('SetThemeBrushResource("PanelBackgroundBrush"') -or
    -not $windowCode.Contains('SetThemeBrushResource("PrimaryTextBrush"') -or
    -not $windowCode.Contains('SetThemeBrushResource("SecondaryTextBrush"') -or
    -not $windowCode.Contains('SetThemeBrushResource("BorderSubtleBrush"') -or
    $main -notmatch 'x:Name="NavigationOrderList"' -or
    $windowCode -notmatch 'private void ApplyNavigationOrder' -or
    $windowCode -notmatch 'private void RebuildNavigationOrderEditor' -or
    $windowCode -notmatch 'NavigationOrderMove_Click' -or
    $appConfig -notmatch 'NavItemsOrder') {
  throw "Theme brush refresh or persisted navigation order support is incomplete."
}

if ($service -notmatch 'ProcessPriorityClass\.High' -or
    $service -notmatch 'GetAutoPerformanceProfile' -or
    $service -notmatch 'Fatal, Error, Warning, Message, Info' -or
    $service -notmatch 'D3DSCache' -or
    $service -notmatch 'Unity.*cache') {
  throw "The game FPS boost and temporary-cache maintenance are incomplete."
}

$obsoleteAppId = '705' + '970'
if ($service -notmatch 'steam_appid\.txt' -or
    $service -notmatch 'File\.WriteAllText\(steamAppIdPath, "1017180"' -or
    $service -notmatch 'File\.ReadAllText\(steamAppIdPath\)' -or
    $service -notmatch 'IsSteamLibraryPath\(gamePath\)' -or
    $service -notmatch 'steam://rungameid/1017180' -or
    $service -notmatch 'UseShellExecute = true' -or
    $service.Contains($obsoleteAppId)) {
  throw "Steam AppID creation, stale-ID repair, or the official Steam launch protocol is incorrect."
}

if ($service -notmatch 'releases/latest' -or
    $service -notmatch 'CheckForLauncherUpdateAsync' -or
    $service -notmatch 'HorizonLoader-win-x64\.zip' -or
    $service -notmatch 'DownloadAndStageLauncherUpdateAsync' -or
    $service -notmatch 'Environment\.SpecialFolder\.LocalApplicationData' -or
    $service -notmatch 'UpdateStaging' -or
    $service -notmatch 'ZipFile\.OpenRead' -or
    $service -notmatch 'ExtractToFile' -or
    $service -notmatch 'StartRobocopyLauncherUpdate' -or
    $service -notmatch '_updateService' -or
    $service -notmatch 'OpenLauncherUpdateFolderAsync' -or
    -not $updateService.Contains('Start-Process -FilePath $TargetExe -WorkingDirectory $TargetDir') -or
    -not $updateService.Contains('ParentPid') -or
    -not $updateService.Contains('Start-Sleep -Milliseconds 1000') -or
    -not $updateService.Contains('Encoding.Unicode.GetBytes(script)') -or
    -not $updateService.Contains('Convert.ToBase64String') -or
    -not $updateService.Contains('ArgumentList.Add("-EncodedCommand")') -or
    -not $updateService.Contains('var targetExecutable = Path.Combine(targetDirectory, "HorizonLoader.exe")') -or
    -not $updateService.Contains('Remove-Item -LiteralPath $SourceDir -Recurse -Force') -or
    $updateService.Contains('ArgumentList.Add("-File")') -or
    -not $appCode.Contains('HorizonLoader автоматично перезапускається з оновленої папки')) {
  throw "The launcher updater must use UTF-16LE Base64 PowerShell, preserve Unicode paths, copy with Robocopy, wait one second, restart the installed EXE with its target working directory, and clean staging."
}

if ($viewModel -notmatch 'CheckForLauncherUpdate' -or
    $viewModel -notmatch 'UpdateLauncherNow' -or
    $viewModel -notmatch 'StartRobocopyLauncherUpdate' -or
    $viewModel -notmatch 'Application\.Current\?\.Shutdown' -or
    $viewModel -notmatch 'OpenLauncherUpdateFolder' -or
    $viewModel -notmatch 'HasStagedLauncherUpdate' -or
    $appConfig -notmatch 'LauncherVersion' -or
    $viewModel -notmatch 'AppConfig\.LauncherVersion' -or
    $main -notmatch 'CheckForLauncherUpdateCommand' -or
    $main -notmatch 'UpdateLauncherNowCommand' -or
    $main -notmatch 'OpenLauncherUpdateFolderCommand' -or
    $main -notmatch 'CurrentLauncherVersionText' -or
    $main -notmatch 'LauncherUpdateStatus' -or
    $main -match 'Text="\{Binding HasStagedLauncherUpdate\}"') {
  throw "The About card is missing user-triggered checking, staging status, or the open-update-folder action."
}

if ($workflow -notmatch 'softprops/action-gh-release@v2' -or
    $workflow -notmatch 'contents:\s+write' -or
    $workflow -notmatch 'make_latest:\s+true' -or
    $workflow -notmatch 'generate_release_notes:\s+true' -or
    $workflow -notmatch 'needs\.build\.outputs\.release_tag' -or
    $workflow -notmatch 'version\.txt' -or
    $workflow -notmatch 'release_tag=v\$version' -or
    $workflow -notmatch '-p:Version=\$\{\{ steps\.version\.outputs\.version \}\}' -or
    $workflow -match 'github\.run_number|GITHUB_RUN_NUMBER' -or
    $workflow -notmatch 'git log -n 5') {
  throw "Canonical semantic-version releases and publishing are incomplete."
}

$selfSigningCommand = 'New' + '-SelfSignedCertificate'
$genericSelfSigningCommand = 'New' + '-SelfSigned'
if ($workflow.Contains($selfSigningCommand) -or
    $workflow.Contains($genericSelfSigningCommand)) {
  throw "Temporary self-signed certificate generation must not be part of the release workflow."
}

if ($main -notmatch 'Config\.EnableUnityPerformanceMode' -or
    $main -notmatch 'Повне дискове логування HorizonCore Engine' -or
    $main -notmatch 'ClearGameCacheCommand' -or
    $main -match 'OptimizeBepInExLogging') {
  throw "FPS Boost settings card or its commands are missing."
}

if (-not $service.Contains('GetAutoPerformanceProfile') -or
    -not $service.Contains('Environment.ProcessorCount') -or
    -not $service.Contains('GC.GetGCMemoryInfo()') -or
    -not $service.Contains('ProcessPriorityClass.AboveNormal') -or
    -not $service.Contains('ProcessPriorityClass.High') -or
    -not $service.Contains('ProcessorAffinity') -or
    -not $service.Contains('MinWorkingSet') -or
    -not $service.Contains('Uri.EscapeDataString') -or
    -not $service.Contains('steam://rungameid/1017180')) {
  throw "Automatic PC profiling and clean Steam/manual launch parameter handling are incomplete."
}

if (-not $viewModel.Contains('LaunchParametersMode') -or
    -not $viewModel.Contains('ManualLaunchArguments') -or
    -not $viewModel.Contains('AutoLaunchProfileText') -or
    -not $viewModel.Contains('private async Task LaunchGame()') -or
    -not $main.Contains('Автопідбір під мій ПК') -or
    -not $main.Contains('Ручні параметри запуску') -or
    -not $main.Contains('Config.ManualLaunchArguments')) {
  throw "Automatic/manual launch parameter controls are missing."
}

if ($project -notmatch '<PublishSingleFile>false</PublishSingleFile>' -or
    $project -match '<PublishSingleFile>true</PublishSingleFile>' -or
    $project -notmatch '<AssemblyTitle>HorizonLoader</AssemblyTitle>' -or
    $project -notmatch '<Product>HorizonLoader — Mod Manager for The Long Drive</Product>' -or
    $project -notmatch '<Company>HorizonLoader Open Source</Company>' -or
    $project -notmatch '<Copyright>Copyright © 2024-2026 HorizonLoader</Copyright>' -or
    $project -notmatch '<Description>Open-source mod manager and launcher for The Long Drive</Description>' -or
    $versionProps -notmatch 'version\.txt' -or
    $versionProps -notmatch [regex]::Escape('<Version>$(HorizonLoaderVersion)</Version>') -or
    $canonicalVersion -notmatch $versionPattern -or
    $workflow -notmatch 'version\.txt' -or
    $workflow -notmatch [regex]::Escape($versionPattern) -or
    $workflow -match 'github\.run_number|GITHUB_RUN_NUMBER' -or
    $project -notmatch [regex]::Escape('<Version>$(HorizonLoaderVersion)</Version>') -or
    $installerProject -notmatch [regex]::Escape('<Version>$(HorizonLoaderVersion)</Version>') -or
    $project -notmatch [regex]::Escape('<AssemblyVersion>$(Version).0</AssemblyVersion>') -or
    $project -notmatch [regex]::Escape('<FileVersion>$(Version).0</FileVersion>') -or
    $project -notmatch [regex]::Escape('<InformationalVersion>$(Version)</InformationalVersion>') -or
    $installerProject -notmatch [regex]::Escape('<AssemblyVersion>$(Version).0</AssemblyVersion>') -or
    $installerProject -notmatch [regex]::Escape('<FileVersion>$(Version).0</FileVersion>') -or
    $installerProject -notmatch [regex]::Escape('<InformationalVersion>$(Version)</InformationalVersion>')) {
  throw "Non-single-file publishing or canonical semantic-version metadata is missing."
}

if ($service -match '-p:PublishSingleFile=true' -or
    $project -match '<PublishSingleFile>true</PublishSingleFile>') {
  throw "Single-file publishing must remain disabled."
}
$plugin = Get-Content -Raw -Encoding UTF8 "HorizonInGameMenu/Plugin.cs"
$loaderProject = Get-Content -Raw -Encoding UTF8 "HorizonLoader.csproj"
$companionProject = Get-Content -Raw -Encoding UTF8 "HorizonInGameMenu/HorizonInGameMenu.csproj"
$service = Get-Content -Raw -Encoding UTF8 "Services/ModService.cs"
$coreRuntime = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/HorizonCorePlugin.cs"
$runtimeSupport = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/LegacyRuntimeSupport.cs"
$coreCompatibility = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/LegacyCompatibility.cs"
$companionPresence = Get-Content -Raw -Encoding UTF8 "HorizonInGameMenu/OnlinePresenceService.cs"
$launcherPresence = Get-Content -Raw -Encoding UTF8 "Services/OnlinePresenceService.cs"
$appConfig = Get-Content -Raw -Encoding UTF8 "Models/AppConfig.cs"
$viewModel = Get-Content -Raw -Encoding UTF8 "ViewModels/MainViewModel.cs"
$presenceWorker = Get-Content -Raw -Encoding UTF8 "docs/cloudflare-presence-worker.js"

if ($companionProject -notmatch '<TargetFramework>netstandard2.0</TargetFramework>' -or
    $loaderProject -notmatch 'netstandard2.0\\HorizonInGameMenu.dll' -or
    $workflow -notmatch 'netstandard2.0/HorizonInGameMenu.dll') {
  throw "The in-game companion must target and bundle .NET Standard 2.0."
}

if ($app -match "BannerScale" -or $main -match "BannerScale") {
  throw "BannerScale reference remains in XAML."
}

$templates = [regex]::Matches($main, "(?s)<DataTemplate\b.*?</DataTemplate>")
foreach ($template in $templates) {
  if ($template.Value -match "Storyboard\.TargetName") {
    throw "Storyboard.TargetName found inside a DataTemplate."
  }
}

if ($loaderProject -notmatch 'Compile Remove="HorizonInGameMenu') {
  throw "HorizonLoader.csproj does not exclude HorizonInGameMenu sources."
}

if ($plugin -match "\binit\s*;") {
  throw "init-only property detected in netstandard2.0 companion."
}

if ($plugin -notmatch 'Mathf.Clamp\(Screen.width \* 0.78f, 760f, 1180f\)' -or
    $plugin -notmatch 'Mathf.Clamp\(Screen.height \* 0.80f, 520f, 820f\)' -or
    $plugin -notmatch 'OverlayColor' -or
    $plugin -notmatch 'HORIZON OVERLAY' -or
    $plugin -notmatch 'Time.unscaledDeltaTime' -or
    $plugin -notmatch '_wasCursorVisible' -or
    $plugin -notmatch '_prevLockState' -or
    $plugin -notmatch 'OverlayTab.MyMods' -or
    $plugin -notmatch 'OverlayTab.Catalog' -or
    $plugin -notmatch 'OverlayTab.Notes' -or
    $plugin -notmatch 'private void DrawSidebar\(' -or
    $plugin -notmatch 'BackupSavesAsync' -or
    $plugin -notmatch 'DownloadCatalogItemAsync' -or
    $plugin -notmatch 'ingame_notes.txt' -or
    $plugin -notmatch 'GUI.TextArea') {
  throw "The responsive Steam-style in-game overlay feature set is incomplete."
}

if ($companionProject -notmatch 'UnityEngine\.Modules" Version="2021\.3\.33" IncludeAssets="compile"') {
  throw "UnityEngine.Modules compile-only reference is missing."
}

if ($companionProject -notmatch 'BepInEx\.Core" Version="5\.4\.21" IncludeAssets="compile"') {
  throw "BepInEx.Core compile-only reference is missing."
}

$emulator = Get-Content -Raw -Encoding UTF8 "HorizonInGameMenu/LegacyEmulator.cs"
if ($companionProject -notmatch 'Reference Include="Mono\.Cecil"' -or
    $companionProject -notmatch '<Private>false</Private>' -or
    $companionProject -notmatch 'BepInExCoreDirectory.*BepInEx\\core' -or
    $companionProject -notmatch 'mono\.cecil\\0\.11\.5\\lib\\netstandard2\.0\\Mono\.Cecil\.dll' -or
    $emulator -notmatch 'AssemblyDefinition\.ReadAssembly' -or
    $emulator -notmatch 'GetMainScriptInstance' -or
    $emulator -notmatch 'GetMissingFieldValue' -or
    $plugin -notmatch 'Assembly\.Load\(translatedBytes\)' -or
    $plugin -notmatch 'PrepareLegacyModInstance' -or
    $plugin -notmatch 'Емулятор 2023' -or
    $main -notmatch 'Config\.EnableLegacyCompatibilityEmulator') {
  throw "Legacy 2023-to-2024 compatibility emulator or Mono.Cecil reference is incomplete."
}

if ($companionProject -notmatch 'LegacyRuntimeSupport\.cs' -or
    $coreRuntime -notmatch 'LegacyAssemblyDependencyOrder\.Sort' -or
    $coreRuntime -notmatch 'DatabaseLoadSucceeded' -or
    $coreRuntime -notmatch 'HasPendingLegacyDatabaseCallbacks' -or
    $coreRuntime -notmatch 'IsLegacyModReadyForRuntimeCallbacks' -or
    $plugin -notmatch 'LegacyAssemblyDependencyOrder\.Sort' -or
    $plugin -notmatch 'HasPendingEmbeddedLegacyDatabaseCallbacks' -or
    $plugin -notmatch 'IsEmbeddedLegacyModReadyForRuntimeCallbacks' -or
    $runtimeSupport -notmatch 'AssemblyDefinition\.ReadAssembly' -or
    $runtimeSupport -notmatch 'AssemblyReferences' -or
    $runtimeSupport -notmatch 'LegacyReflectionShim' -or
    $emulator -notmatch 'LegacyReflectionShim\.GetMethodSafe' -or
    $coreCompatibility -notmatch 'LegacyReflectionShim\.GetMethodSafe') {
  throw "Classic TLDLoader dependency ordering, dbLoad gating or ambiguous reflection compatibility is incomplete."
}

if ($appConfig -match 'DefaultPresenceEndpointUrl|OnlinePresenceEndpoint|NormalizePresenceEndpoint' -or
    $launcherPresence -notmatch 'DefaultEndpoint = "https://horizon-online\.moshakm\.workers\.dev"' -or
    $launcherPresence -notmatch 'X-Horizon-Client' -or
    $launcherPresence -notmatch 'HorizonLoader-Client-2026' -or
    $launcherPresence -notmatch 'TryAddWithoutValidation' -or
    $launcherPresence -notmatch 'CheckConnectionAsync' -or
    $launcherPresence -notmatch 'presence\.Ok' -or
    $companionPresence -notmatch 'DefaultEndpoint = "https://horizon-online\.moshakm\.workers\.dev"' -or
    $companionPresence -notmatch 'X-Horizon-Client' -or
    $companionPresence -notmatch 'HorizonLoader-Client-2026' -or
    $companionPresence -notmatch 'TryAddWithoutValidation' -or
    $viewModel -notmatch 'GameModeStatusText' -or
    $viewModel -notmatch 'LauncherPresenceCount' -or
    $viewModel -match 'OnlinePresenceEndpoint|CheckPresenceConnectionAsync|PresenceConnectionTestStatus' -or
    $viewModel -notmatch 'new OnlinePresenceService' -or
    $main -match 'OnlinePresenceEndpoint|PresenceConnectionTestStatus|CheckPresenceConnectionCommand' -or
    $main -notmatch 'Config\.ShowOnlineCounterInHeader' -or
    $main -notmatch 'GameModeStatusText' -or
    $presenceWorker -notmatch 'X-Horizon-Client' -or
    $presenceWorker -notmatch 'HorizonLoader-Client-2026' -or
    $presenceWorker -notmatch 'error: "forbidden"' -or
    $presenceWorker -notmatch '}, 403\)') {
  throw "HorizonOnline privacy hardening is incomplete: endpoint remains configurable or the required client header/403 guard is missing."
}

$searchRequests = [regex]::Matches($service, 'api\.github\.com/search/repositories\?').Count
if ($searchRequests -ne 4 -or
    -not $service.Contains('q=%22The+Long+Drive%22&sort=updated&per_page=100') -or
    -not $service.Contains('q=%22TheLongDrive%22&sort=updated&per_page=100') -or
    -not $service.Contains('q=topic:the-long-drive&per_page=100') -or
    -not $service.Contains('q=%22TLD%22+mod+OR+plugin+OR+loader&per_page=100') -or
    -not $service.Contains('github-mod-discovery-v2.json') -or
    -not $service.Contains('tldloader-community-json-v2.json') -or
    -not $service.Contains('catalog_cache_v2.json') -or
    -not $service.Contains('CommunityTldJsonCacheDuration') -or
    -not $service.Contains('CatalogCacheDuration')) {
  throw "Catalog discovery must use the four requested 100-result searches with versioned one-hour caches."
}

if ($service -notmatch 'LegacyTldRegistryUrl' -or
    $service -notmatch 'WorkshopTLDMods/-/raw/WorkshopDatabase8\.6/Workshop/modlist_3\.json' -or
    $service -notmatch '2023 Legacy') {
  throw "The legacy TLDModLoader registry integration is missing."
}

if ($service -notmatch 'ScanLocalModsAsync' -or
    $service -notmatch 'BepInEx.*plugins' -or
    $service -notmatch 'TheLongDrive.*Mods' -or
    $service -notmatch '\.dll\.disabled') {
  throw "Automatic local mod scanning is missing."
}

if ($service -notmatch 'IsNexusModsUrl' -or
    $service -notmatch 'og:title' -or
    $service -notmatch 'og:image' -or
    $service -notmatch 'og:description') {
  throw "Nexus Mods OpenGraph metadata support is missing."
}

if ($service -notmatch '_githubReleaseCache' -or
    $service -notmatch 'GetGitHubReleaseAsync') {
  throw "Lazy, cached release lookup is missing."
}

if ($service -notmatch 'github-mod-discovery-v2\.json' -or
    $service -notmatch 'TimeSpan\.FromHours\(1\)') {
  throw "One-hour persistent GitHub search cache is missing."
}

if ($service -notmatch '"HideManagerGameObject",\s*"false"' -or
    $service -notmatch '"Enabled",\s*"true"' -or
    $service -notmatch '"LogLevels",\s*"Fatal, Error, Warning, Message, Info"') {
  throw "BepInEx Chainloader and full disk logging configuration is missing."
}

if ($plugin -notmatch 'HorizonInGameMenuHost' -or
    $plugin -notmatch 'HideFlags\.HideAndDontSave' -or
    $plugin -notmatch 'HorizonOverlayBehaviour') {
  throw "Persistent in-game overlay host is missing."
}

foreach ($requiredOverlayToken in @(
  '_wasCursorVisible',
  '_prevLockState',
  'Cursor.visible = _wasCursorVisible',
  'Cursor.lockState = _prevLockState',
  'Mathf.Clamp(Screen.width * 0.78f, 760f, 1180f)',
  'Mathf.Clamp(Screen.height * 0.80f, 520f, 820f)',
  'new Color(0.005f, 0.008f, 0.012f, 0.54f)',
  'const float sidebarWidth = 198f',
  'GUILayout.BeginScrollView',
  'private void DrawSidebar()',
  'private void RefreshOverlayCaches()',
  'now + 0.5f',
  'now + 0.75f',
  'HORIZON OVERLAY',
  'DateTime.Now.ToString',
  'Time.unscaledDeltaTime',
  'e.Use',
  'Мої моди',
  'Каталог',
  'Нотатки',
  'Зробити швидкий бекап сейву',
  'Завантажити в гру',
  'ingame_notes.txt'
)) {
  if ($plugin -notmatch [regex]::Escape($requiredOverlayToken)) {
    throw "In-game overlay requirement is missing: $requiredOverlayToken"
  }
}

$catalogGridStart = $catalogMarkup.IndexOf('<ListBox Grid.Row="1" ItemsSource="{Binding CatalogRows}"')
$catalogGridEnd = if ($catalogGridStart -ge 0) { $catalogMarkup.IndexOf("</ListBox>", $catalogGridStart) } else { -1 }
$catalogGridMarkup = if ($catalogGridStart -ge 0 -and $catalogGridEnd -gt $catalogGridStart) {
  $catalogMarkup.Substring($catalogGridStart, $catalogGridEnd - $catalogGridStart)
} else { "" }
if ([string]::IsNullOrWhiteSpace($catalogGridMarkup) -or
    $catalogGridMarkup -notmatch 'VirtualizingPanel.IsVirtualizing="True"' -or
    $catalogGridMarkup -notmatch 'VirtualizingPanel.VirtualizationMode="Recycling"' -or
    $catalogGridMarkup -notmatch 'ItemsSource="{Binding}"' -or
    $catalogGridMarkup -notmatch '<UniformGrid Columns="5"') {
  throw "Grid catalog must virtualize five-card rows instead of creating every mod card at once."
}

if ($main -notmatch 'ItemsSource="{Binding ModsView}"' -or
    $main -notmatch 'CatalogViewModeKey.*?Value="Grid"' -or
    $main -notmatch 'CatalogViewModeKey.*?Value="CompactList"' -or
    $main -notmatch 'VirtualizingPanel.IsVirtualizing="True"' -or
    $main -notmatch 'VirtualizingPanel.VirtualizationMode="Recycling"' -or
    $main -notmatch 'ScrollViewer.CanContentScroll="True"' -or
    $main -notmatch '<VirtualizingStackPanel\s*/>') {
  throw "Direct per-mod catalog cards and the virtualized compact list are required."
}

if ($main -match 'Width="344"' -or
    $main -notmatch 'HorizontalAlignment="Stretch"\s+HorizontalContentAlignment="Center"' -or
    $main -notmatch '<UniformGrid Columns="5"\s*/>' -or
    $viewModel -notmatch 'i \+= 5' -or
    $viewModel -notmatch 'var end = Math\.Min\(i \+ 5, filtered\.Count\)' -or
    $main -notmatch 'Padding="10,6"' -or
    $main -notmatch 'ModDetailsBannerHost' -or
    $main -notmatch 'ModDetailsVideoPreview_Click' -or
    $main -notmatch 'CategoryAccentBrush' -or
    $main -notmatch 'CategoryIconGeometry' -or
    $main -notmatch 'ImageCache\.Url' -or
    $main -notmatch 'CatalogSearchBox') {
  throw "Five-column catalog, category/banner preview or pinned search UI is missing."
}

if ($main -notmatch 'Height="32"' -or
    $main -notmatch 'ActiveDownloadName' -or
    $main -notmatch 'ActiveDownloadProgress' -or
    $main -notmatch 'ActiveDownloadStatus' -or
    $main -notmatch 'IsDownloadProgressIndeterminate' -or
    $viewModel -notmatch 'BeginDownloadTracking' -or
    $viewModel -notmatch 'EndDownloadTracking' -or
    $viewModel -notmatch 'PropertyChanged \+= TrackedDownload_PropertyChanged' -or
    $modService -notmatch 'Extracting archive' -or
    $modService -notmatch 'onDownloadStarted') {
  throw "Steam-style module download bar or live download/extraction tracking is missing."
}

if ($plugin -notmatch 'DrawOverlayFooter' -or
    $plugin -notmatch 'panelRect\.yMax - 28f' -or
    $plugin -notmatch '_footerStatusContent!\.text' -or
    $plugin -notmatch 'Пошук модів\.\.\.' -or
    $plugin -notmatch 'GUI\.GetNameOfFocusedControl' -or
    $plugin -notmatch 'TextClipping\.Clip') {
  throw "In-game overlay footer positioning, cached status content or mod-search placeholder is missing."
}

if ($plugin -notmatch 'private void LateUpdate\(' -or
    $plugin -notmatch 'Cursor\.visible = true' -or
    $plugin -notmatch 'Cursor\.lockState = CursorLockMode\.None' -or
    $plugin -notmatch 'GUILayout\.BeginScrollView' -or
    $plugin -notmatch '_contentScrollPos' -or
    $plugin -notmatch 'firstVisible' -or
    $plugin -notmatch 'lastVisible' -or
    $plugin -notmatch 'fixedWidth = 14f') {
  throw "In-game overlay cursor unlock, shared scrolling or virtualized list rendering is missing."
}

if ($mainWindowCode -notmatch 'DashboardTile_MouseDown' -or
    $mainWindowCode -notmatch 'MinimumHorizontalDragDistance' -or
    $mainWindowCode -notmatch 'MinimumVerticalDragDistance' -or
    $viewModel -notmatch 'Config\.AutoCheckForUpdates' -or
    $viewModel -notmatch 'No local saves found' -or
    $modService -notmatch 'using System\.Globalization;' -or
    $modService -notmatch 'Task<bool> BackupSavesAsync' -or
    $modService -notmatch 'steam_appid\.txt' -or
    $modService -notmatch 'steam://rungameid/1017180' -or
    $modService -notmatch 'InstallCompanionAsync' -or
    $modService -notmatch 'BackupDisabledPath' -or
    $modService -notmatch 'maxExpandedArchiveBytes' -or
    $modService -notmatch 'maxModDownloadBytes' -or
    $modService -notmatch 'libraryfolders\.vdf' -or
    $modService -notmatch 'Registry\.GetValue' -or
    $modService -notmatch '_companionInstallGate' -or
     $modService -notmatch 'CopyFileAtomicallyAsync\(source, destination, ct\)' -or
    $viewModel -notmatch 'RebuildDashboardTiles\(\)' -or
    $windowCode -notmatch 'nexusmods\.com' -or
    $windowCode -notmatch 'youtu\.be') {
  throw "Functional safety audit failed for dashboard drag/localization, Steam paths, companion deployment, external links or archive install."
}

$appConfig = Get-Content -Raw -Encoding UTF8 "Models/AppConfig.cs"
$imageCache = Get-Content -Raw -Encoding UTF8 "Services/ImageCacheService.cs"
$localizationService = Get-Content -Raw -Encoding UTF8 "Localization/LocalizationService.cs"
$horizonCorePreloaderProject = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Preloader/HorizonCore.Preloader.csproj"
$horizonCoreRuntimeProject = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/HorizonCore.Runtime.csproj"
$horizonCorePreloaderCode = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Preloader/Entrypoint.cs"
$horizonCoreRuntimeCode = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/HorizonCorePlugin.cs"
$horizonCoreLegacyCode = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/LegacyCompatibility.cs"
$legacyDatabaseBridge = Get-Content -Raw -Encoding UTF8 "HorizonCore/HorizonCore.Runtime/LegacyTldDatabaseBridge.cs"

 if ($horizonCorePreloaderProject -notmatch '<TargetFramework>netstandard2.0</TargetFramework>' -or
   $horizonCorePreloaderProject -notmatch '<PackageReference Include="Mono\.Cecil" Version="0\.11\.5"' -or
     $horizonCorePreloaderCode -notmatch 'TargetDLLs' -or
     $horizonCorePreloaderCode -notmatch 'Mono\.Cecil' -or
     $horizonCorePreloaderCode -notmatch 'static void Patch\(ref AssemblyDefinition assembly\)' -or
     $horizonCorePreloaderCode -notmatch 'static void Initialize\(\)' -or
     $horizonCorePreloaderCode -notmatch 'static void Finish\(\)' -or
     $horizonCoreRuntimeProject -notmatch '<TargetFramework>netstandard2.0</TargetFramework>' -or
     $horizonCoreRuntimeCode -notmatch 'HorizonCoreHost' -or
     $horizonCoreRuntimeCode -notmatch 'HideFlags.None' -or
     $horizonCoreRuntimeCode -notmatch 'DontDestroyOnLoad' -or
     $horizonCoreRuntimeCode -notmatch 'HorizonMods.*plugins' -or
     $horizonCoreRuntimeCode -notmatch 'BepInEx.*plugins' -or
     $horizonCoreRuntimeCode -notmatch 'BaseUnityPlugin' -or
     $horizonCoreRuntimeCode -notmatch 'BepInDependency' -or
     $horizonCoreRuntimeCode -notmatch 'TLDLoader.Mod' -or
     $horizonCoreRuntimeCode -notmatch 'Assembly.Load\(translated\)' -or
     $horizonCoreLegacyCode -notmatch 'Mono.Cecil' -or
     $service -notmatch 'DeployHorizonCoreAsync' -or
     $service -notmatch 'BepInEx' -or
     $service -notmatch 'patchers' -or
     $service -notmatch 'HorizonCore\.Preloader\.dll' -or
     $service -notmatch 'DeployLegacyTldLoaderPayloadAsync' -or
     $horizonCoreRuntimeCode -notmatch 'TargetGameVersion' -or
     $horizonCoreRuntimeCode -notmatch 'EnsureBundledLegacyLoaderPayload' -or
     $service -notmatch 'HorizonMods' -or
     $service -notmatch 'plugins') {
   throw "HorizonCore preloader/runtime deployment, BepInEx compatibility or legacy bridge is incomplete."
 }

if ($horizonCoreRuntimeCode -notmatch 'SetupSettings' -or
    $horizonCoreRuntimeCode -notmatch 'DbLoadActions' -or
    $horizonCoreRuntimeCode -notmatch 'DispatchLegacyDatabaseLoadCallbacks' -or
    $horizonCoreRuntimeCode -notmatch 'dbLoad' -or
    $plugin -notmatch 'SetupSettings' -or
    $plugin -notmatch 'DbLoadActions' -or
    $plugin -notmatch 'DispatchEmbeddedLegacyDatabaseLoadCallbacks' -or
    $legacyDatabaseBridge -notmatch 'Assembly-CSharp' -or
    $legacyDatabaseBridge -notmatch 'itemdatabase' -or
    $legacyDatabaseBridge -notmatch 'graklap' -or
    $legacyDatabaseBridge -notmatch 'attachablescript' -or
    $companionProject -notmatch 'LegacyTldDatabaseBridge.cs') {
  throw "Classic TLDLoader SetupSettings/dbLoad lifecycle bridge or itemdatabase readiness gate is incomplete."
}

if ($modService -notmatch 'GetActiveLegacyTldLoaderEntryPoint' -or
    $modService -notmatch 'File\.Exists\(nativeEntryPoint\)' -or
    $modService -notmatch 'ReferencesAssembly\(assemblyCSharp, "TLDLoader", exactName: true\)' -or
    $modService -notmatch 'HorizonCore Engine active' -or
    $modService -match 'var hasTldLoader = HasLegacyTldModLoader\(gamePath\)') {
  throw "HorizonCore status must require a real version.dll or patched Assembly-CSharp entry point."
}

if ($modService -notmatch 'pluginAssemblies = manifest\.Files' -or
    $modService -notmatch 'Path\.GetExtension\(file\.RelativePath\)\.Equals\("\.dll"' -or
    $modService -notmatch 'File\.Move\(path\.Active, path\.Disabled\)' -or
    $modService -notmatch 'File\.Move\(path\.Disabled, path\.Active\)' -or
    $modService -notmatch 'GetArchivePackageFolderName' -or
    $modService -notmatch 'ExtractToFile\(target, true\)') {
  throw "Archive extraction must preserve all files while toggling plugin DLLs only."
}

if ($viewModel -notmatch 'InstallPath = mod\.InstallPath' -or
    $viewModel -notmatch 'IsEnabled = mod\.IsEnabled' -or
    $viewModel -notmatch 'RememberInstalledMod\(mod\)' -or
    $appConfig -notmatch 'public string InstallPath' -or
    $appConfig -notmatch 'public bool IsEnabled') {
  throw "Installed mod path and enable-state metadata must be persisted in config.json."
}

if ($windowCode -notmatch 'mod\.IsEnabled = true' -or
    $windowCode -notmatch 'mod\.IsEnabled = false' -or
    $windowCode -notmatch 'ToggleModCommand\.Execute\(mod\)' -or
    $plugin -notmatch 'File\.Move\(enabledPath, disabledPath\)' -or
    $plugin -notmatch 'File\.Move\(disabledPath, enabledPath\)' -or
    $plugin -notmatch 'Зміни набудуть чинності після перезапуску гри') {
  throw "WPF and in-game mod toggles must rename files and refresh the visible state."
}

if ($plugin -notmatch 'Chainloader\.DependencyErrors' -or
    $plugin -notmatch '\[Error' -or
    $plugin -notmatch 'LogOutput\.log') {
  throw "BepInEx dependency/load failures must be inspected for startup notifications."
}

if ($appCode -match 'Interlocked\.Exchange\(ref _crashDialogShown, 1\)' -or
    $appCode -notmatch 'ShowEmergencyRecoveryAsync\(ex\)' -or
    $imageCache -notmatch 'MaxCachedImageBytes' -or
    $imageCache -notmatch 'Guid\.NewGuid\(\).*tmp' -or
    $windowCode -notmatch '_detailsCts\?\.Cancel\(\)') {
  throw "Crash recovery, bounded image caching or window cancellation regression detected."
}

 if ($workflow -notmatch 'dotnet build HorizonCore/HorizonCore.Preloader/HorizonCore.Preloader.csproj --configuration Release --no-restore -warnaserror' -or
     $workflow -notmatch 'dotnet build HorizonCore/HorizonCore.Runtime/HorizonCore.Runtime.csproj --configuration Release --no-restore -warnaserror' -or
     $workflow -notmatch 'dotnet build HorizonInGameMenu/HorizonInGameMenu.csproj --configuration Release --no-restore -warnaserror' -or
     $workflow -notmatch 'dotnet build HorizonLoader.csproj --configuration Release --no-restore -warnaserror') {
   throw "All four projects must compile with compiler warnings treated as errors."
 }

if ($project -notmatch 'HorizonCore\\HorizonCore\.Runtime\\bin\\\$\(Configuration\)\\netstandard2\.0\\HorizonCore\.Runtime\.dll' -or
    $project -notmatch 'CopyRuntimeAssetsToPublish' -or
    $updateService -notmatch 'HorizonCore\.Runtime\.dll') {
  throw "Launcher output and updater must carry HorizonCore.Runtime.dll beside HorizonLoader.exe."
}

if ($workflow -notmatch 'publish/HorizonCore\.Runtime\.dll' -or
    $workflow -notmatch 'publish/HorizonInGameMenu\.dll' -or
    $workflow -notmatch 'publish/HorizonCore/HorizonCore\.Runtime\.dll') {
  throw "The release payload must contain HorizonCore.Runtime.dll beside HorizonLoader.exe and in HorizonCore."
}

if ($service -notmatch 'Runtime/HorizonCore\.Runtime\.dll' -or
    $service -notmatch 'Plugins/HorizonCore\.Runtime\.dll' -or
    $service -notmatch 'BepInEx/plugins/HorizonCore\.Runtime\.dll' -or
    $service -notmatch 'BepInEx/plugins/HorizonLoader/HorizonCore\.Runtime\.dll' -or
    $service -notmatch 'Runtime/HorizonInGameMenu\.dll' -or
    $service -notmatch 'Plugins/HorizonInGameMenu\.dll' -or
    $service -notmatch 'BepInEx/plugins/HorizonInGameMenu\.dll' -or
    $service -notmatch 'FilesHaveSameSha256' -or
    $service -notmatch 'IOException' -or
    $service -notmatch 'keeping the existing working copy and continuing') {
  throw "Launcher DLL discovery/copy must cover alternate runtime/plugin layouts and tolerate locked working copies."
}

if ($workflow -notmatch 'publish/HorizonCore/HorizonCore\.Runtime\.dll' -or
    $workflow -notmatch 'publish/HorizonInGameMenu\.dll' -or
    $workflow -notmatch 'Verify published files') {
  throw "Release publishing must bundle and verify HorizonCore.Runtime.dll and HorizonInGameMenu.dll."
}

if ($viewModel -notmatch 'GetImageAsync\(string url, int decodePixelWidth = 360' -or
    $windowCode -notmatch 'GetImageAsync\(url, 720, ct\)') {
  throw "Catalog covers must default to 360 px while detailed gallery screenshots may decode at 720 px."
}

if ($imageCache -notmatch 'MaxMemoryEntries = 60' -or
    $imageCache -notmatch 'MaxMemoryBytes = 32L? ?\*? ?1024L? ?\*? ?1024L?' -or
    $imageCache -notmatch '_downloadSemaphore = new\(4, 4\)' -or
    $imageCache -notmatch 'BitmapCacheOption\.OnLoad' -or
    $imageCache -notmatch 'DecodePixelWidth = decodePixelWidth' -or
    $imageCache -notmatch '\.Freeze\(\)' -or
    $imageCache -notmatch 'CleanupExpiredCacheFilesAsync' -or
    $imageCache -notmatch 'TimeSpan' -or
    $viewModel -notmatch 'TimeSpan\.FromMilliseconds\(250\)' -or
    $viewModel -notmatch '_catalogSearchDebounceTimer\.Start\(\)' -or
    $viewModel -notmatch 'LoadConfigAsync\(_shutdown\.Token\)' -or
    $modService -notmatch 'Task\.Run\(LoadConfig, cancellationToken\)' -or
    $viewModel -notmatch '_configLoadTask\.WaitAsync' -or
    $windowCode -notmatch 'ContentRendered \+=' -or
    $windowCode -notmatch 'AnimateWindowContentEntry\(\)' -or
    $main -notmatch 'VirtualizingPanel\.ScrollUnit="Pixel"' -or
    $main -notmatch 'VirtualizingPanel\.VirtualizationMode="Recycling"') {
  throw "Image LRU/concurrency/decode limits, search debounce, async config startup or list virtualization are incomplete."
}

if ($main -notmatch 'CaptionHeight="36"' -or
    $main -notmatch 'ResizeBorderThickness="7"' -or
    $main -notmatch 'GlassFrameThickness="0"' -or
    $main -notmatch 'x:Name="MainWindowContentScale"' -or
    $windowCode -notmatch 'protected override void OnSourceInitialized' -or
    $windowCode -notmatch 'WsPopup' -or
    $windowCode -notmatch 'style & ~WsPopup' -or
    $windowCode -notmatch 'WsCaption' -or
    $windowCode -notmatch 'WsThickFrame' -or
    $windowCode -notmatch 'WsMinimizeBox' -or
    $windowCode -notmatch 'WsMaximizeBox' -or
    $windowCode -notmatch 'GetWindowLongPtrCompat' -or
    $windowCode -notmatch 'SetWindowLongPtrCompat' -or
    $windowCode -notmatch 'DwmSetWindowAttribute' -or
    $windowCode -notmatch 'TimeSpan\.FromMilliseconds\(160\)') {
  throw "Native Windows minimize/maximize/snap chrome or 160 ms window reveal animation is incomplete."
}

if ($windowCode -notmatch 'UpdateEcoMode\(\)' -or
    $windowCode -notmatch '_liveBackgroundStoryboard\?\.Pause\(this\)' -or
    $windowCode -notmatch 'CustomWallpaperVideo\.Pause\(\)' -or
    $windowCode -notmatch 'GC\.Collect\(2, GCCollectionMode\.Optimized\)' -or
    $windowCode -notmatch 'SetProcessWorkingSetSize' -or
    $windowCode -notmatch '_gameProcessTimer\.Interval = TimeSpan\.FromSeconds\(5\)' -or
    $viewModel -notmatch 'CleanupExpiredCacheFilesAsync' -or
    $viewModel -notmatch 'TimeSpan\.FromDays\(14\)' -or
    $windowCode -notmatch 'RefreshSettingsStorageOverviewAsync' -or
    $windowCode -notmatch 'RefreshSettingsInstalledModFilesAsync') {
  throw "Eco/idle mode, process working-set trim, 14-day cache cleanup or async settings scans are incomplete."
}

if (-not $imageCache.Contains('MaxMemoryEntries = 60') -or
    -not $imageCache.Contains('MaxMemoryBytes = 32L * 1024L * 1024L') -or
    -not $imageCache.Contains('_downloadSemaphore = new(4, 4)') -or
    -not $imageCache.Contains('isExpired = info.LastWriteTimeUtc < cutoffUtc')) {
  throw "Image cache must keep at most 60/32 MB LRU entries, limit to four transfers and clean only expired/corrupt files."
}

if ($appCode -match 'Task\.WhenAll\(initialization' -or
    $appCode -match 'InitializeBeforeDisplayAsync\(\)' -or
    $appCode -notmatch 'window\.Show\(\)' -or
    $appCode -notmatch 'await Task\.Yield\(\)' -or
    $windowCode -notmatch 'await InitializeBeforeDisplayAsync\(\)' -or
    $windowCode -notmatch 'private async Task LoadCustomWallpaperAsync') {
  throw "Application startup must show the window first and defer initialization after ContentRendered."
}

if ($main -match 'SelectedValue="\{Binding Config\.TargetGameVersion' -or
    $main -match 'Гілка гри / Engine branch' -or
    $main -match 'ComboBoxItem Tag="2023 Legacy"' -or
    $main -notmatch 'SettingsPanelGame' -or
    $main -notmatch 'InstalledGameBranchText' -or
    $viewModel -notmatch 'DetectConfiguredGameBranchAsync' -or
    $viewModel -notmatch 'nameof\(AppConfig\.GamePath\)' -or
    $viewModel -notmatch 'DetectInstalledGameBranch\(gamePath\)' -or
    $viewModel -notmatch 'Config\.TargetGameVersion = !string\.IsNullOrWhiteSpace\(detected\)' -or
    $viewModel -notmatch 'TimeSpan\.FromMilliseconds\(350\)') {
  throw "Game branch must be detected automatically from the selected game folder and rendered only as an information badge."
}

if ($main -notmatch 'MouseLeftButtonUp="ColorShadeSurface_MouseLeftButtonUp"' -or
    $main -notmatch 'MouseLeftButtonDown="HueSpectrumSlider_MouseLeftButtonDown"' -or
    $main -notmatch 'MouseMove="HueSpectrumSlider_MouseMove"' -or
    $main -notmatch 'MouseLeftButtonUp="HueSpectrumSlider_MouseLeftButtonUp"' -or
    $main -notmatch 'TextWrapping="Wrap" TextTrimming="None"' -or
    $windowCode -notmatch 'surface\.CaptureMouse\(\)' -or
    $windowCode -notmatch 'slider\.CaptureMouse\(\)' -or
    $windowCode -notmatch '_isDraggingColorShade' -or
    $windowCode -notmatch '_isDraggingHueSpectrum' -or
    $windowCode -notmatch 'ReleaseMouseCapture\(\)' -or
    $windowCode -notmatch 'CommitPickedColor\(\)') {
  throw "HSV saturation/value and hue controls must support captured mouse dragging and update the selected accent live."
}

$detailsMediaStart = $windowCode.IndexOf('private async Task PopulateDetailsMediaAsync')
$detailsMediaEnd = $windowCode.IndexOf('private void AddDetailsImage', $detailsMediaStart)
$detailsMediaCode = if ($detailsMediaStart -ge 0 -and $detailsMediaEnd -gt $detailsMediaStart) {
  $windowCode.Substring($detailsMediaStart, $detailsMediaEnd - $detailsMediaStart)
} else { "" }

if ($main -notmatch 'ModDetailsScreenshotsScroll' -or
    $main -notmatch 'StackPanel x:Name="ModDetailsScreenshotsPanel" Orientation="Horizontal"' -or
    $windowCode -notmatch 'Stretch = Stretch\.UniformToFill' -or
    $detailsMediaCode -match '\.Take\(12\)' -or
    $main -notmatch 'Натисніть на фото, щоб відкрити на весь екран' -or
    $main -notmatch 'x:Name="LightboxImage".*Stretch="Uniform"' -or
    $main -notmatch 'LightboxPrevious_Click' -or
    $main -notmatch 'LightboxNext_Click' -or
    $main -notmatch 'LightboxClose_Click' -or
    $main -notmatch 'Lightbox_BackgroundMouseLeftButtonDown' -or
    $windowCode -notmatch '_detailsGalleryImages' -or
    $windowCode -notmatch 'NavigateLightbox\(' -or
    $windowCode -notmatch 'e\.Key == Key\.Escape') {
  throw "Every mod screenshot must render in the horizontal gallery with fullscreen image navigation and close actions."
}

if ($localizationService -notmatch 'TranslationCache\.Clear\(\)' -or
    $localizationService -notmatch 'SetCurrentLanguage\(' -or
    $localizationService -notmatch 'TranslationCache\.TryGetValue' -or
    $localizationService -notmatch 'Click a photo to view it full screen' -or
    $viewModel -notmatch 'public void RefreshAllLocalizedTexts\(' -or
    $viewModel -notmatch 'OnPropertyChanged\(string\.Empty\)' -or
    $windowCode -notmatch 'private void RefreshAllLocalizedTexts\(' -or
    $windowCode -notmatch 'A delayed cache read must never replace a newer user selection' -or
    $windowCode -notmatch 'RefreshAllLocalizedTexts\(\);') {
  throw "Language changes must invalidate the translation cache and refresh the full WPF visual tree and ViewModel bindings."
}

if ($main -notmatch 'PreviewMouseWheel="MainWindow_PreviewMouseWheel"' -or
    $main -notmatch 'x:Name="SettingsContentScroll"[\s\S]{0,260}VirtualizingPanel\.ScrollUnit="Pixel"' -or
    $main -notmatch 'VirtualizingPanel\.ScrollUnit="Pixel"' -or
    $windowCode -notmatch 'CompositionTarget\.Rendering \+= SmoothScroll_Rendering' -or
    $windowCode -notmatch 'ScrollToVerticalOffset\(' -or
    $windowCode -notmatch 'FindVisualParent<Viewport3D>' -or
    $app -notmatch 'x:Name="PART_LineUpButton"[\s\S]{0,300}Opacity="0"[\s\S]{0,120}Focusable="False"' -or
    $app -notmatch 'x:Name="PART_LineDownButton"[\s\S]{0,300}Opacity="0"[\s\S]{0,120}Focusable="False"' -or
    $app -notmatch 'PageUpCommand[\s\S]{0,350}Opacity="0"[\s\S]{0,120}Focusable="False"' -or
    $app -notmatch 'PageDownCommand[\s\S]{0,350}Opacity="0"[\s\S]{0,120}Focusable="False"' -or
    $app -notmatch 'Opacity="0" Focusable="False"' -or
    $app -notmatch 'CornerRadius="4" Background="#334155"' -or
    $app -notmatch 'Value="#475569"' -or
    $main -notmatch 'VirtualizingPanel\.ScrollUnit="Pixel"') {
  throw "Smooth inertia scrolling and transparent scrollbar page buttons with a dark thumb are incomplete."
}


$catalogCardTemplate = [regex]::Match(
  $main,
  '(?s)<DataTemplate x:Key="ModCardTemplate">.*?</DataTemplate>'
).Value
$catalogInstallButton = [regex]::Match(
  $catalogCardTemplate,
  '<Button(?=[^>]*Content="{Binding DownloadButtonText}")[^>]*/>'
)
$catalogDetailsButton = [regex]::Match(
  $catalogCardTemplate,
  '<Button(?=[^>]*DataContext\.DetailsButtonText)[^>]*/>'
)
if ([string]::IsNullOrWhiteSpace($catalogCardTemplate) -or
    -not $catalogInstallButton.Success -or
    -not $catalogDetailsButton.Success -or
    $catalogInstallButton.Value -notmatch 'HorizontalAlignment="Stretch"' -or
    $catalogDetailsButton.Value -notmatch 'HorizontalAlignment="Stretch"' -or
    $catalogCardTemplate -notmatch '<StackPanel Grid.Row="2"[^>]*HorizontalAlignment="Stretch"[^>]*VerticalAlignment="Stretch"' -or
    $main -notmatch '<ItemsControl ItemsSource="{Binding}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Stretch">' -or
    $main -notmatch '<ContentControl Content="{Binding}" ContentTemplate="{StaticResource ModCardTemplate}" HorizontalAlignment="Stretch" HorizontalContentAlignment="Stretch" VerticalContentAlignment="Stretch" MinWidth="0"/>') {
  throw "Catalog install/details actions and their ItemsControl presenters must stretch across the complete mod card."
}

$navigationDragHandle = [regex]::Match(
  $main,
  '(?s)<Button x:Name="NavigationDragHandle".*?</Button>'
).Value
if ([string]::IsNullOrWhiteSpace($navigationDragHandle) -or
    $navigationDragHandle -notmatch 'Background="#1E293B"' -or
    $navigationDragHandle -notmatch 'Cursor="SizeAll"' -or
    $navigationDragHandle -notmatch 'shell:WindowChrome\.IsHitTestVisibleInChrome="True"' -or
    $navigationDragHandle -notmatch 'PreviewMouseLeftButtonDown="NavigationDragHandle_MouseLeftButtonDown"' -or
    $navigationDragHandle -notmatch 'PreviewMouseMove="NavigationDragHandle_MouseMove"' -or
    $navigationDragHandle -notmatch 'PreviewMouseLeftButtonUp="NavigationDragHandle_MouseLeftButtonUp"' -or
    $windowCode -notmatch 'Position: "Left"' -or
    $windowCode -notmatch 'Position: "Right"' -or
    $windowCode -notmatch 'Position: "Top"' -or
    $windowCode -notmatch 'Position: "Bottom"' -or
    $windowCode -notmatch 'handle\.CaptureMouse\(\)' -or
    $windowCode -notmatch 'private void FinishNavigationDrag') {
  throw "The navigation grip must be a visible WindowChrome hit target and support captured four-edge docking."
}

if ($main -notmatch 'Text="LIVE PREVIEW"' -or
    $main -notmatch 'x:Name="AppearancePreviewThemeText"' -or
    $main -notmatch 'x:Name="AppearancePreviewDockText"' -or
    $main -notmatch 'x:Name="AppearancePreviewThemeBadge"' -or
    $main -notmatch 'x:Name="AppearancePreviewDockBadge"' -or
    $main -notmatch 'x:Name="AppearancePreviewLayout" Height="118"' -or
    $windowCode -notmatch 'AppearancePreviewThemeText\.Text\s*=' -or
    $windowCode -notmatch 'AppearancePreviewDockText\.Text\s*=' -or
    $windowCode -notmatch 'AppearancePreviewSidebar\.Width = 54d' -or
    $windowCode -notmatch 'AppearancePreviewSidebar\.Height = 30d' -or
    $windowCode -notmatch 'ApplyAppearancePreviewLayout\(\)') {
  throw "The compact LIVE PREVIEW must reflect current theme, accent and all four navigation positions."
}

$centeredColorInfo = [regex]::Match(
  $main,
  '(?s)<StackPanel Grid\.Column="1" Margin="10,0,10,0" Width="180".*?</StackPanel>'
).Value
if ([string]::IsNullOrWhiteSpace($centeredColorInfo) -or
    $centeredColorInfo -notmatch 'x:Name="ColorPickerTargetText"[^>]*TextAlignment="Center"[^>]*HorizontalAlignment="Stretch"' -or
    $centeredColorInfo -notmatch 'x:Name="ColorPickerCurrentPreview"[^>]*HorizontalAlignment="Center"') {
  throw "HEX 1/HEX 2 and the selected color sample must remain centered beside the HSV palette."
}

Write-Host "Static audit passed."
