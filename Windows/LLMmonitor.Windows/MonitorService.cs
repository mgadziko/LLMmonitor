using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace LLMmonitor.Windows;

public sealed class MonitorService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };
    private static readonly string[] NvidiaFields =
    [
        "index", "name", "memory.total", "memory.used", "temperature.gpu",
        "utilization.gpu", "power.draw", "driver_version"
    ];

    public async Task<List<ModelInfo>> PollModelsAsync(Machine machine, CancellationToken token = default)
    {
        var root = $"http://{machine.Address}:{machine.Port}";
        using var response = await Http.GetAsync(root + PathFor(machine.ServerKind), token);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var models = machine.ServerKind switch
        {
            ServerKind.Ollama => ParseOllama(doc.RootElement),
            ServerKind.LMStudio => ParseLMStudio(doc.RootElement),
            _ => ParseOpenAI(doc.RootElement)
        };

        if (machine.ServerKind == ServerKind.OpenAICompatible)
        {
            try
            {
                using var propsResponse = await Http.GetAsync(root + "/props", token);
                if (propsResponse.IsSuccessStatusCode)
                {
                    using var props = JsonDocument.Parse(await propsResponse.Content.ReadAsStringAsync(token));
                    ResolveLoadedGGUF(models, props.RootElement);
                }
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!token.IsCancellationRequested) { }
        }
        return models.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<List<Machine>> ScanAsync(CancellationToken token = default)
    {
        var subnet = LocalIPv4Subnet();
        if (subnet is null) return [];

        var candidates = new List<(string Ip, int Port, ServerKind Kind)>();
        for (var host = 1; host <= 254; host++)
        {
            candidates.Add(($"{subnet}.{host}", 11434, ServerKind.Ollama));
            candidates.Add(($"{subnet}.{host}", 11435, ServerKind.OpenAICompatible));
            candidates.Add(($"{subnet}.{host}", 1234, ServerKind.LMStudio));
            candidates.Add(($"{subnet}.{host}", 8080, ServerKind.OpenAICompatible));
        }

        using var gate = new SemaphoreSlim(64);
        var tasks = candidates.Select(async candidate =>
        {
            await gate.WaitAsync(token);
            try
            {
                var machine = new Machine
                {
                    DisplayName = KnownName(candidate.Ip) ?? candidate.Ip,
                    Address = candidate.Ip,
                    Port = candidate.Port,
                    ServerKind = candidate.Kind
                };
                var models = await PollModelsAsync(machine, token);
                return new Machine
                {
                    DisplayName = machine.DisplayName,
                    Address = machine.Address,
                    Port = machine.Port,
                    ServerKind = machine.ServerKind,
                    Models = models,
                    IsOnline = true,
                    LastSeen = DateTimeOffset.Now
                };
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch { return null; }
            finally { gate.Release(); }
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        return results.Where(m => m is not null).Cast<Machine>().ToList();
    }

    public async Task<HardwareProfile?> ProbeHardwareAsync(Machine machine, CancellationToken token = default)
    {
        var command = $"nvidia-smi --query-gpu={string.Join(',', NvidiaFields)} --format=csv,noheader";
        var start = new ProcessStartInfo
        {
            FileName = "ssh.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-o"); start.ArgumentList.Add("BatchMode=yes");
        start.ArgumentList.Add("-o"); start.ArgumentList.Add("ConnectTimeout=4");
        start.ArgumentList.Add(machine.SshHost ?? machine.DisplayName);
        start.ArgumentList.Add(command);

        try
        {
            using var process = Process.Start(start);
            if (process is null) return null;
            var stdout = process.StandardOutput.ReadToEndAsync(token);
            var stderr = process.StandardError.ReadToEndAsync(token);
            await process.WaitForExitAsync(token);
            var output = await stdout;
            _ = await stderr;
            if (process.ExitCode != 0) return null;
            var profile = ParseNvidiaSmi(output);
            return profile.Gpus.Count == 0 ? null : profile;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    public static string? LocalIPv4Subnet()
    {
        var adapters = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Where(n => !new[] { "virtual", "vEthernet", "wsl", "vmware", "virtualbox", "tailscale", "vpn" }
                .Any(marker => n.Name.Contains(marker, StringComparison.OrdinalIgnoreCase) || n.Description.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .ThenBy(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 1 : 2);
        foreach (var adapter in adapters)
        {
            foreach (var item in adapter.GetIPProperties().UnicastAddresses)
            {
                if (item.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(item.Address)) continue;
                var bytes = item.Address.GetAddressBytes();
                if (bytes[0] == 169 && bytes[1] == 254) continue;
                return $"{bytes[0]}.{bytes[1]}.{bytes[2]}";
            }
        }
        return null;
    }

    public static HardwareProfile ParseNvidiaSmi(string text)
    {
        var profile = new HardwareProfile();
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(',').Select(p => p.Trim()).ToArray();
            if (parts.Length < 8 || !int.TryParse(parts[0], out var index)) continue;
            profile.Gpus.Add(new GpuInfo
            {
                Index = index,
                Name = parts[1],
                TotalMemory = Unit(parts[2], "MiB"),
                UsedMemory = Unit(parts[3], "MiB"),
                Temperature = Unit(parts[4], "°C"),
                Utilization = Unit(parts[5], "%"),
                Power = Unit(parts[6], "W")
            });
            profile.DriverVersion ??= parts[7];
        }
        return profile;
    }

    private static string PathFor(ServerKind kind) => kind switch
    {
        ServerKind.Ollama => "/api/tags",
        ServerKind.LMStudio => "/api/v0/models",
        _ => "/v1/models"
    };

    public static List<ModelInfo> ParseOllama(JsonElement root)
    {
        var result = new List<ModelInfo>();
        if (!root.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in models.EnumerateArray())
        {
            var name = String(item, "name");
            if (name is null) continue;
            result.Add(new ModelInfo
            {
                Name = name,
                SizeBytes = Long(item, "size"),
                ModifiedAt = Date(item, "modified_at")
            });
        }
        return result;
    }

    public static List<ModelInfo> ParseLMStudio(JsonElement root)
    {
        var result = new List<ModelInfo>();
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in data.EnumerateArray())
        {
            var name = String(item, "id");
            if (name is not null) result.Add(new ModelInfo { Name = name, ContextLength = Int(item, "max_context_length") });
        }
        return result;
    }

    public static List<ModelInfo> ParseOpenAI(JsonElement root)
    {
        var result = new List<ModelInfo>();
        if (!root.TryGetProperty("data", out var data) && !root.TryGetProperty("models", out data)) return result;
        if (data.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in data.EnumerateArray())
        {
            var name = String(item, "id") ?? String(item, "name") ?? String(item, "model");
            if (name is not null) result.Add(new ModelInfo { Name = name });
        }
        return result;
    }

    public static void ResolveLoadedGGUF(List<ModelInfo> models, JsonElement props)
    {
        var alias = String(props, "model_alias");
        var path = String(props, "model_path");
        if (alias is null || path is null) return;
        var fileName = Path.GetFileName(path);
        if (!fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) return;
        var name = fileName[..^5];
        name = System.Text.RegularExpressions.Regex.Replace(name, @"-\d{5}-of-\d{5}$", "");
        foreach (var model in models.Where(m => m.Name == alias))
        {
            model.ApiAlias = alias;
            model.Name = name;
        }
    }

    private static string? KnownName(string ip) => ip switch
    {
        "192.168.4.57" => "GreenLotus",
        "192.168.4.78" => "Hal",
        "192.168.4.54" => "Cheyenne",
        "192.168.4.101" => "Cheyenne",
        "192.168.4.150" => "BlackLotus",
        "192.168.4.164" => "Organon",
        "192.168.4.165" => "WhiteLotus",
        "192.168.5.226" or "192.168.5.242" => "Cartouche",
        _ => null
    };

    private static string? String(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Long(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.TryGetInt64(out var number) ? number : null;

    private static int? Int(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.TryGetInt32(out var number) ? number : null;

    private static DateTimeOffset? Date(JsonElement element, string key) =>
        DateTimeOffset.TryParse(String(element, key), out var value) ? value : null;

    private static string? Unit(string value, string unit) =>
        string.IsNullOrWhiteSpace(value) || value.Equals("[N/A]", StringComparison.OrdinalIgnoreCase) ? null : $"{value} {unit}";
}
