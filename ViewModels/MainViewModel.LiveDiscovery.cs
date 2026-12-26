using HorizonLoader.Services;
using HorizonLoader.Models;
using System.Windows;

namespace HorizonLoader.ViewModels;

public partial class MainViewModel
{
    private readonly ModDiscoveryService _liveDiscoveryService = new();

    public string LiveDiscoveryStatusText { get; private set; } = string.Empty;

    private async Task MergeLiveDiscoveryAsync(
        List<ModItem> catalog,
        CancellationToken cancellationToken)
    {
        if (!Config.UseOnlineCatalog)
            return;

        try
        {
            var query = string.IsNullOrWhiteSpace(SearchText)
                ? "the long drive"
                : SearchText.Trim();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));

            var githubTask = _liveDiscoveryService.SearchGitHubAsync(query, timeout.Token);
            var nexusTask = _liveDiscoveryService.SearchNexusModsAsync(query, timeout.Token);

            await Task.WhenAll(githubTask, nexusTask).ConfigureAwait(false);

            var seen = new HashSet<string>(
                catalog.Select(mod => mod.Id),
                StringComparer.OrdinalIgnoreCase);

            foreach (var mod in githubTask.Result.Concat(nexusTask.Result))
            {
                if (string.IsNullOrWhiteSpace(mod.Id) || !seen.Add(mod.Id))
                    continue;

                if (IsGodot2026Detected && mod.EngineKind != GameEngineKind.Godot4)
                    continue;

                mod.Language = Language;
                catalog.Add(mod);
            }

            LiveDiscoveryStatusText = Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? $"Live discovery: {catalog.Count} total catalog entries."
                : $"Живий пошук: у каталозі {catalog.Count} записів.";

            await Application.Current.Dispatcher.InvokeAsync(() =>
                OnPropertyChanged(nameof(LiveDiscoveryStatusText)));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LiveDiscoveryStatusText = Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? $"Live discovery unavailable • {ex.GetBaseException().Message}"
                : $"Живий пошук недоступний • {ex.GetBaseException().Message}";

            await Application.Current.Dispatcher.InvokeAsync(() =>
                OnPropertyChanged(nameof(LiveDiscoveryStatusText)));
        }
    }
}
