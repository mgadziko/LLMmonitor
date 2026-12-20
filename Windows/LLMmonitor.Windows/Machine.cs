using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace LLMmonitor.Windows;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ServerKind
{
    Ollama,
    OpenAICompatible,
    LMStudio
}

public sealed class ModelInfo
{
    public string Name { get; set; } = "";
    public string? ApiAlias { get; set; }
    public long? SizeBytes { get; set; }
    public int? ContextLength { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }
}

public sealed class GpuInfo
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public string? TotalMemory { get; set; }
    public string? UsedMemory { get; set; }
    public string? Temperature { get; set; }
    public string? Utilization { get; set; }
    public string? Power { get; set; }
}

public sealed class HardwareProfile
{
    public string Source { get; set; } = "nvidia-smi";
    public DateTimeOffset ObservedAt { get; set; } = DateTimeOffset.Now;
    public string? DriverVersion { get; set; }
    public List<GpuInfo> Gpus { get; set; } = [];
}

public sealed class Machine : INotifyPropertyChanged
{
    private bool _isOnline;
    private string? _lastError;
    private DateTimeOffset? _lastSeen;
    private List<ModelInfo> _models = [];
    private HardwareProfile? _hardwareProfile;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string DisplayName { get; set; } = "";
    public string Address { get; set; } = "";
    public int Port { get; set; } = 11434;
    public ServerKind ServerKind { get; set; } = ServerKind.Ollama;
    public string? SshHost { get; set; }

    public List<ModelInfo> Models
    {
        get => _models;
        set { _models = value ?? []; Changed(); Changed(nameof(ModelSummary)); }
    }

    public HardwareProfile? HardwareProfile
    {
        get => _hardwareProfile;
        set { _hardwareProfile = value; Changed(); Changed(nameof(GpuSummary)); }
    }

    public bool IsOnline
    {
        get => _isOnline;
        set { _isOnline = value; Changed(); Changed(nameof(StatusText)); }
    }

    public DateTimeOffset? LastSeen
    {
        get => _lastSeen;
        set { _lastSeen = value; Changed(); Changed(nameof(LastSeenText)); }
    }

    public string? LastError
    {
        get => _lastError;
        set { _lastError = value; Changed(); }
    }

    [JsonIgnore] public string StatusText => IsOnline ? "Online" : "Offline";
    [JsonIgnore] public string ModelSummary => Models.Count == 0 ? "—" : string.Join(", ", Models.Select(m => m.Name));
    [JsonIgnore] public string GpuSummary => HardwareProfile?.Gpus.Count > 0
        ? string.Join(" + ", HardwareProfile.Gpus.GroupBy(g => g.Name).Select(g => g.Count() > 1 ? $"{g.Count()}× {g.Key}" : g.Key))
        : "Unknown";
    [JsonIgnore] public string LastSeenText => LastSeen?.LocalDateTime.ToString("g") ?? "Never";
    [JsonIgnore] public string Endpoint => $"{Address}:{Port}";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void NotifyInventoryChanged()
    {
        Changed(nameof(Models));
        Changed(nameof(ModelSummary));
        Changed(nameof(GpuSummary));
    }

    private void Changed([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
