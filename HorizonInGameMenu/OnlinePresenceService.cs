using System;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HorizonInGameMenu;

internal sealed class OnlinePresenceService : IDisposable
{
    private const string DefaultEndpoint = "https://horizon-online.moshakm.workers.dev";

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

    public OnlinePresenceService(string mode)
    {
        _sessionId = ReadClientSessionIdFromConfig();
        _mode = string.Equals(mode, "game", StringComparison.OrdinalIgnoreCase) ? "game" : "launcher";
        _http.Timeout = TimeSpan.FromSeconds(10);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader-InGamePresence/1.0");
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

    public void Start()
    {
        if (_disposed || _loopTask is not null)
            return;

        _loopTask = RunAsync();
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
            var endpoint = ReadEndpointFromConfig();
            lock (_sync)
            {
                _isConfigured = !string.IsNullOrWhiteSpace(endpoint);
                if (!_isConfigured)
                    _lastHeartbeatSucceeded = false;
            }

            if (string.IsNullOrWhiteSpace(endpoint))
                return;

            try
            {
                var url = NormalizeEndpoint(endpoint);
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

                var responseJson = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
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
        }
        finally
        {
            _heartbeatGate.Release();
        }
    }

    private static string ReadEndpointFromConfig()
    {
        var endpoint = ReadPresenceSettingsFromConfig()?.Endpoint;
        return string.IsNullOrWhiteSpace(endpoint)
            ? DefaultEndpoint
            : NormalizeBaseEndpoint(endpoint);
    }

    private static string ReadClientSessionIdFromConfig()
    {
        var configuredId = ReadPresenceSettingsFromConfig()?.ClientSessionId;
        return Guid.TryParse(configuredId, out var parsedId)
            ? parsedId.ToString("N")
            : Guid.NewGuid().ToString("N");
    }

    private static PresenceSettings? ReadPresenceSettingsFromConfig()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HorizonLoader",
                "config.json");

            if (!File.Exists(path))
                return null;

            var json = File.ReadAllText(path);
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            var serializer = new DataContractJsonSerializer(typeof(PresenceSettings));
            return serializer.ReadObject(stream) as PresenceSettings;
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeBaseEndpoint(string? value)
    {
        var endpoint = (value ?? string.Empty).Trim().TrimEnd('/');
        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            return endpoint;
        }

        return DefaultEndpoint;
    }

    private static string NormalizeEndpoint(string endpoint)
    {
        endpoint = NormalizeBaseEndpoint(endpoint);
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

    public void LeaveNow()
    {
        if (Interlocked.Exchange(ref _leaveRequested, 1) != 0)
            return;

        _shutdown.Cancel();
        var endpoint = ReadEndpointFromConfig();
        if (string.IsNullOrWhiteSpace(endpoint))
            return;

        var ownsHeartbeatGate = false;
        try
        {
            ownsHeartbeatGate = _heartbeatGate.Wait(TimeSpan.FromSeconds(2));
            if (!ownsHeartbeatGate)
                return;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var leaveClient = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            leaveClient.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader-InGamePresence/1.0");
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
            // The worker's TTL remains a fallback if Unity terminates before the leave completes.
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
        public string Mode { get; set; } = "game";
    }

    [DataContract]
    private sealed class PresenceSettings
    {
        [DataMember(Name = "OnlinePresenceEndpoint")]
        public string? Endpoint { get; set; }

        [DataMember(Name = "ClientSessionId")]
        public string? ClientSessionId { get; set; }
    }

    [DataContract]
    private sealed class PresenceHeartbeatRequest
    {
        [DataMember(Name = "sessionId")]
        public string SessionId { get; set; } = string.Empty;

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = "game";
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
