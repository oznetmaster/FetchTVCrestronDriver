// Copyright (c) 2026 Neil Colvin.
// Licensed under MIT with Commons Clause. See LICENSE in the repository root.

namespace FetchTVCrestronDriver;

public sealed partial class Receiver
{
    private async Task WatchSourceSelectionAsync(Session session)
    {
        var token = session.Stop.Token;
        FetchPauseRouteGuard? watching = null;
        var selection = new FetchWakeSelection();
        try
        {
            while (!token.IsCancellationRequested)
            {
                var guard = routeGuard;
                if (!ReferenceEquals(watching, guard))
                {
                    watching = guard;
                    selection = new FetchWakeSelection();
                }
                if (guard?.Settings.SourceId is not int source)
                {
                    await Task.Delay(2000, token).ConfigureAwait(false);
                    continue;
                }

                try
                {
                    using var routes = new FetchHomeRoutes(guard.Settings);
                    using (var opening = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        opening.CancelAfter(TimeSpan.FromSeconds(8));
                        await routes.ConnectAsync(opening.Token).ConfigureAwait(false);
                    }
                    while (!token.IsCancellationRequested && ReferenceEquals(routeGuard, guard))
                    {
                        using var reading = CancellationTokenSource.CreateLinkedTokenSource(token);
                        reading.CancelAfter(TimeSpan.FromSeconds(8));
                        bool selected = FetchPauseRouteGuard.IsFetchVideoSelected(source,
                            await routes.ReadZonesAsync(reading.Token).ConfigureAwait(false));
                        if (selection.Observe(selected) && state.Standby == true)
                        {
                            await QueueAsync(async (remote, ct) =>
                            {
                                // Native Power On may have succeeded while the fallback was queued.
                                if ((await remote.RefreshAsync(ct).ConfigureAwait(false))?.Standby != true ||
                                    !ReferenceEquals(routeGuard, guard)) return;
                                using var confirm = CancellationTokenSource.CreateLinkedTokenSource(ct);
                                confirm.CancelAfter(TimeSpan.FromSeconds(8));
                                if (!FetchPauseRouteGuard.IsFetchVideoSelected(source,
                                    await routes.ReadZonesAsync(confirm.Token).ConfigureAwait(false))) return;
                                log.Info("Fetch source selected in Home; waking the receiver from confirmed standby.");
                                await remote.PowerAsync(true, ct).ConfigureAwait(false);
                            }).ConfigureAwait(false);
                        }
                        await Task.Delay(1750, token).ConfigureAwait(false);
                    }
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    log.Warning("Fetch source wake lookup unavailable (" + error.GetType().Name + ").");
                    await Task.Delay(TimeSpan.FromSeconds(8), token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) when (token.IsCancellationRequested) { }
    }
}

internal sealed class FetchWakeSelection
{
    private bool? previous;

    internal bool Observe(bool selected)
    {
        bool changedToSelected = previous == false && selected;
        previous = selected;
        return changedToSelected;
    }
}
