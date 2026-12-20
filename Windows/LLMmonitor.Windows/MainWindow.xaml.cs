using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LLMmonitor.Windows;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly MonitorService _service = new();
    private readonly string _dataPath;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool _busy;
    private Machine? _selectedMachine;

    public ObservableCollection<Machine> Machines { get; } = [];

    public Machine? SelectedMachine
    {
        get => _selectedMachine;
        set { _selectedMachine = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedMachine))); ShowDetails(value); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LLMmonitor");
        Directory.CreateDirectory(directory);
        _dataPath = Path.Combine(directory, "machines.json");
        LoadMachines();
        UpdateCounts();
        _timer.Tick += async (_, _) => { if (!_busy) await RefreshAllAsync(includeHardware: false); };
        Loaded += async (_, _) =>
        {
            _timer.Start();
            await RefreshAllAsync(includeHardware: true);
        };
    }

    private void LoadMachines()
    {
        try
        {
            if (File.Exists(_dataPath))
            {
                var loaded = JsonSerializer.Deserialize<List<Machine>>(File.ReadAllText(_dataPath), JsonOptions) ?? [];
                foreach (var machine in loaded) AddToCollection(machine);
                if (Machines.Count > 0) return;
            }
        }
        catch { FooterStatus.Text = "Saved machine list could not be read; starting with the common fleet."; }

        AddToCollection(new Machine { DisplayName = "Cheyenne", Address = "192.168.4.54", Port = 11434, ServerKind = ServerKind.Ollama, SshHost = "cheyenne" });
        AddToCollection(new Machine { DisplayName = "Hal", Address = "192.168.4.78", Port = 11435, ServerKind = ServerKind.OpenAICompatible, SshHost = "hal" });
        AddToCollection(new Machine { DisplayName = "GreenLotus", Address = "192.168.4.57", Port = 11435, ServerKind = ServerKind.OpenAICompatible, SshHost = "greenlotus" });
        AddToCollection(new Machine { DisplayName = "BlackLotus", Address = "192.168.4.150", Port = 11435, ServerKind = ServerKind.OpenAICompatible, SshHost = "blacklotus" });
        AddToCollection(new Machine { DisplayName = "WhiteLotus", Address = "192.168.4.165", Port = 11435, ServerKind = ServerKind.OpenAICompatible, SshHost = "whitelotus" });
        AddToCollection(new Machine { DisplayName = "Organon", Address = "192.168.4.164", Port = 11434, ServerKind = ServerKind.Ollama, SshHost = "organon" });
        Save();
    }

    private void AddToCollection(Machine machine)
    {
        machine.PropertyChanged += (_, _) => { UpdateCounts(); ShowDetails(SelectedMachine); };
        Machines.Add(machine);
    }

    private void Save()
    {
        try { File.WriteAllText(_dataPath, JsonSerializer.Serialize(Machines.ToList(), JsonOptions)); }
        catch (Exception ex) { FooterStatus.Text = $"Could not save machine list: {ex.Message}"; }
    }

    private async Task RefreshAllAsync(bool includeHardware)
    {
        if (_busy) return;
        _busy = true;
        SetBusy(true);
        FooterStatus.Text = includeHardware ? "Checking model APIs and SSH hardware profiles…" : "Checking remembered model APIs…";
        try
        {
            using var gate = new SemaphoreSlim(12);
            var tasks = Machines.ToArray().Select(async machine =>
            {
                await gate.WaitAsync();
                try
                {
                    try
                    {
                        var models = await _service.PollModelsAsync(machine);
                        machine.Models = models;
                        machine.IsOnline = true;
                        machine.LastSeen = DateTimeOffset.Now;
                        machine.LastError = null;
                        if (includeHardware && !string.IsNullOrWhiteSpace(machine.SshHost))
                        {
                            var profile = await _service.ProbeHardwareAsync(machine);
                            if (profile is not null) machine.HardwareProfile = profile;
                        }
                    }
                    catch (Exception ex)
                    {
                        machine.IsOnline = false;
                        machine.LastError = ex.Message;
                    }
                }
                finally { gate.Release(); }
            });
            await Task.WhenAll(tasks);
            Save();
            FooterStatus.Text = $"Checked {Machines.Count} remembered endpoints at {DateTime.Now:t}.";
        }
        finally { _busy = false; SetBusy(false); UpdateCounts(); ShowDetails(SelectedMachine); }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync(includeHardware: true);

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        SetBusy(true);
        FooterStatus.Text = "Scanning the local IPv4 /24 for Ollama, llama-server, and LM Studio…";
        try
        {
            var discovered = await _service.ScanAsync();
            var added = 0;
            foreach (var found in discovered)
            {
                var existing = Machines.FirstOrDefault(m => m.Address == found.Address && m.Port == found.Port && m.ServerKind == found.ServerKind);
                if (existing is null) { AddToCollection(found); added++; }
                else
                {
                    existing.Models = found.Models;
                    existing.IsOnline = true;
                    existing.LastSeen = DateTimeOffset.Now;
                    existing.LastError = null;
                }
            }
            Save();
            FooterStatus.Text = $"LAN scan finished: {discovered.Count} services found, {added} new.";
        }
        catch (Exception ex) { FooterStatus.Text = $"LAN scan failed: {ex.Message}"; }
        finally { _busy = false; SetBusy(false); UpdateCounts(); }
    }

    private async void RefreshSelected_Click(object sender, RoutedEventArgs e)
    {
        if (MachinesGrid.SelectedItem is not Machine machine) return;
        try
        {
            var models = await _service.PollModelsAsync(machine);
            machine.Models = models;
            machine.IsOnline = true;
            machine.LastSeen = DateTimeOffset.Now;
            machine.LastError = null;
            if (!string.IsNullOrWhiteSpace(machine.SshHost))
            {
                var profile = await _service.ProbeHardwareAsync(machine);
                if (profile is not null) machine.HardwareProfile = profile;
            }
            Save();
        }
        catch (Exception ex) { machine.IsOnline = false; machine.LastError = ex.Message; Save(); }
    }

    private void RemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        if (MachinesGrid.SelectedItem is not Machine machine) return;
        if (MessageBox.Show($"Remove {machine.DisplayName} from the remembered machine list?", "Remove machine", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Machines.Remove(machine);
        SelectedMachine = null;
        Save();
        UpdateCounts();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddMachineWindow { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Machine is null) return;
        var existing = Machines.FirstOrDefault(m => m.Address == dialog.Machine.Address && m.Port == dialog.Machine.Port && m.ServerKind == dialog.Machine.ServerKind);
        if (existing is not null) { FooterStatus.Text = "That endpoint is already in the library."; return; }
        AddToCollection(dialog.Machine);
        Save();
        _ = RefreshOneAsync(dialog.Machine);
    }

    private async Task RefreshOneAsync(Machine machine)
    {
        try
        {
            machine.Models = await _service.PollModelsAsync(machine);
            machine.IsOnline = true;
            machine.LastSeen = DateTimeOffset.Now;
            machine.LastError = null;
        }
        catch (Exception ex) { machine.IsOnline = false; machine.LastError = ex.Message; }
        Save();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export machine inventory", FileName = "LLMmonitor-machines.csv", Filter = "CSV files (*.csv)|*.csv|Text files (*.txt)|*.txt" };
        if (dialog.ShowDialog(this) != true) return;
        var lines = new List<string> { "Machine,Status,Server,Address,Models,Last seen,Last error" };
        lines.AddRange(Machines.Select(m => string.Join(',', new[] { m.DisplayName, m.StatusText, m.ServerKind.ToString(), m.Endpoint, m.ModelSummary, m.LastSeenText, m.LastError ?? "" }.Select(Csv))));
        File.WriteAllLines(dialog.FileName, lines);
        FooterStatus.Text = $"Exported {Machines.Count} machines.";
    }

    private static string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private void MachinesGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (MachinesGrid.SelectedItem is Machine selected && !ReferenceEquals(SelectedMachine, selected)) SelectedMachine = selected;
    }

    private void ShowDetails(Machine? machine)
    {
        if (!IsLoaded) return;
        DetailName.Text = machine?.DisplayName ?? "Select a machine to inspect it";
        DetailEndpoint.Text = machine is null ? "" : $"{machine.StatusText} · {machine.ServerKind} · {machine.Endpoint}";
        DetailError.Text = machine?.LastError ?? "";
        var gpus = machine?.HardwareProfile?.Gpus ?? [];
        GpuList.ItemsSource = gpus;
        GpuEmpty.Visibility = gpus.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var models = machine?.Models ?? [];
        ModelList.ItemsSource = models;
        ModelsEmpty.Visibility = models.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateCounts()
    {
        if (!IsInitialized) return;
        OnlineCount.Text = Machines.Count(m => m.IsOnline).ToString();
        MachineCount.Text = Machines.Count.ToString();
        ModelCount.Text = Machines.Sum(m => m.Models.Count).ToString();
    }

    private void SetBusy(bool busy)
    {
        RefreshButton.IsEnabled = !busy;
        ScanButton.IsEnabled = !busy;
        AddButton.IsEnabled = !busy;
        RefreshButton.Content = busy ? "Working…" : "Refresh";
    }
}
