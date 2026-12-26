using System;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HorizonLoader.Services;

public sealed class OnlinePresenceService : IDisposable
{
    private const string DefaultEndpoint = "https://horizon-online.moshakm.workers.dev";
    private const string ClientHeaderName = "X-Horizon-Client";
    private const string ClientHeaderValue = "HorizonLoader-Client-2026";
    private readonly string _mode;
    private readonly HttpClient _http = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly SemaphoreSlim _heartbeatGate = new(1, 1);
    private readonly string _sessionId;
    private readonly object _sync = new();
    private int _leaveRequested;
    private Task? _loopTask;
    private bool _disposed;
    private bool _lastHeartbeatSucceeded;
    private bool _isConfigured;
    private int _onlineCount;
    private int _inGameCount;

    public OnlinePresenceService(string mode, string sessionId)
    {
        if (!Guid.TryParse(sessionId, out var parsedSessionId))
            throw new ArgumentException("A valid persistent client session ID is required.", nameof(sessionId));

        _sessionId = parsedSessionId.ToString("N");
        _mode = string.Equals(mode, "game", StringComparison.OrdinalIgnoreCase) ? "game" : "launcher";
        _http.Timeout = TimeSpan.FromSeconds(5);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader-Presence/1.0");
        _http.DefaultRequestHeaders.TryAddWithoutValidation(ClientHeaderName, ClientHeaderValue);
        lock (_sync) _isConfigured = true;
    }

    public bool IsConfigured
    {
        get { lock (_sync) return _isConfigured; }
    }

    public bool LastHeartbeatSucceeded
    {
        get { lock (_sync) return _lastHeartbeatSucceeded; }
    }

    public int OnlineCount
    {
        get { lock (_sync) return _onlineCount; }
    }

    public int InGameCount
    {
        get { lock (_sync) return _inGameCount; }
    }

    public event Action? StatusChanged;

    public void Start()
    {
        if (_disposed || _loopTask is not null)
            return;

        _loopTask = Task.Run(async () =>
        {
            try
            {
                await RunAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                CrashLogger.Write(ex, "HorizonOnline background heartbeat");
            }
        });
    }

    public void HeartbeatNow()
    {
        if (_disposed)
            return;

        _ = Task.Run(async () =>
        {
            try { await HeartbeatAsync(_shutdown.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                CrashLogger.Write(ex, "HorizonOnline immediate heartbeat");
            }
        });
    }

    public async Task<bool> CheckConnectionAsync()
    {
        if (_disposed)
            return false;

        try
        {
            await HeartbeatAsync(_shutdown.Token).ConfigureAwait(false);
            return LastHeartbeatSucceeded;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    private async Task RunAsync()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            await HeartbeatAsync(_shutdown.Token).ConfigureAwait(false);

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), _shutdown.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task HeartbeatAsync(CancellationToken cancellationToken)
    {
        await _heartbeatGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var url = NormalizeEndpoint(DefaultEndpoint);
            try
            {
                var request = new PresenceHeartbeatRequest
                {
                    SessionId = _sessionId,
                    Mode = _mode
                };

                var json = Serialize(request);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await _http.PostAsync(url, content, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException("HTTP " + (int)response.StatusCode);

                var responseJson = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var presence = Deserialize<PresenceHeartbeatResponse>(responseJson)
                    ?? throw new InvalidDataException("Presence response is empty.");
                if (!presence.Ok)
                    throw new InvalidDataException("Presence worker returned ok=false.");

                lock (_sync)
                {
                    _lastHeartbeatSucceeded = true;
                    _onlineCount = Math.Max(0, presence.OnlineCount);
                    _inGameCount = Math.Max(0, presence.InGameCount);
                }
            }
            catch
            {
                lock (_sync)
                {
                    _lastHeartbeatSucceeded = false;
                    _onlineCount = 0;
                    _inGameCount = 0;
                }
            }

            RaiseStatusChanged();
        }
        finally
        {
            _heartbeatGate.Release();
        }
    }

    private static string NormalizeEndpoint(string endpoint)
    {
        endpoint = endpoint.TrimEnd('/');
        return endpoint.EndsWith("/heartbeat", StringComparison.OrdinalIgnoreCase)
            ? endpoint
            : endpoint + "/heartbeat";
    }

    private static string Serialize<T>(T value)
    {
        using var stream = new MemoryStream();
        var serializer = new DataContractJsonSerializer(typeof(T));
        serializer.WriteObject(stream, value);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static T? Deserialize<T>(string json) where T : class
    {
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            var serializer = new DataContractJsonSerializer(typeof(T));
            return serializer.ReadObject(stream) as T;
        }
        catch
        {
            return null;
        }
    }

    private void RaiseStatusChanged()
    {
        try
        {
            StatusChanged?.Invoke();
        }
        catch
        {
        }
    }

    public void LeaveNow()
    {
        if (Interlocked.Exchange(ref _leaveRequested, 1) != 0)
            return;

        _shutdown.Cancel();
        var endpoint = DefaultEndpoint;

        var ownsHeartbeatGate = false;
        try
        {
            // Wait for any cancelled heartbeat before sending leave so it cannot
            // recreate the session record after the removal request.
            ownsHeartbeatGate = _heartbeatGate.Wait(TimeSpan.FromSeconds(2));
            if (!ownsHeartbeatGate)
                return;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var leaveClient = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            leaveClient.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader-Presence/1.0");
            leaveClient.DefaultRequestHeaders.TryAddWithoutValidation(ClientHeaderName, ClientHeaderValue);
            var leave = new PresenceLeaveRequest
            {
                SessionId = _sessionId,
                Mode = _mode
            };
            using var content = new StringContent(Serialize(leave), Encoding.UTF8, "application/json");
            using var response = leaveClient
                .PostAsync(NormalizeLeaveEndpoint(endpoint), content, timeout.Token)
                .GetAwaiter()
                .GetResult();
        }
        catch
        {
            // The worker's 120-second expiry remains the fallback for abrupt shutdowns.
        }
        finally
        {
            if (ownsHeartbeatGate)
                _heartbeatGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        LeaveNow();
        _http.Dispose();
    }

    private static string NormalizeLeaveEndpoint(string endpoint)
    {
        endpoint = endpoint.TrimEnd('/');
        if (endpoint.EndsWith("/heartbeat", StringComparison.OrdinalIgnoreCase))
            endpoint = endpoint.Substring(0, endpoint.Length - "/heartbeat".Length);

        return endpoint.EndsWith("/leave", StringComparison.OrdinalIgnoreCase)
            ? endpoint
            : endpoint + "/leave";
    }

    [DataContract]
    private sealed class PresenceLeaveRequest
    {
        [DataMember(Name = "action")]
        public string Action { get; set; } = "leave";

        [DataMember(Name = "sessionId")]
        public string SessionId { get; set; } = string.Empty;

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = "launcher";
    }

    [DataContract]
    private sealed class PresenceHeartbeatRequest
    {
        [DataMember(Name = "sessionId")]
        public string SessionId { get; set; } = string.Empty;

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = "launcher";
    }

    [DataContract]
    private sealed class PresenceHeartbeatResponse
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "onlineCount")]
        public int OnlineCount { get; set; }

        [DataMember(Name = "inGameCount")]
        public int InGameCount { get; set; }
    }
}
