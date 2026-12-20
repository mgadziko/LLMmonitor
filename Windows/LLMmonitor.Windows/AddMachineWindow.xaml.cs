using System.Windows;
using System.Windows.Controls;

namespace LLMmonitor.Windows;

public partial class AddMachineWindow : Window
{
    public Machine? Machine { get; private set; }

    public AddMachineWindow() => InitializeComponent();

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AddressBox.Text) || !int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535)
        {
            MessageBox.Show(this, "Enter an address and a valid port from 1 to 65535.", "Invalid machine", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var kind = KindBox.SelectedIndex switch
        {
            1 => ServerKind.OpenAICompatible,
            2 => ServerKind.LMStudio,
            _ => ServerKind.Ollama
        };
        Machine = new Machine
        {
            DisplayName = string.IsNullOrWhiteSpace(NameBox.Text) ? AddressBox.Text.Trim() : NameBox.Text.Trim(),
            Address = AddressBox.Text.Trim(),
            Port = port,
            ServerKind = kind,
            SshHost = string.IsNullOrWhiteSpace(SshBox.Text) ? null : SshBox.Text.Trim()
        };
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
