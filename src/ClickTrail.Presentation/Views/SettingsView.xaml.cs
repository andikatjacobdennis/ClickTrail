using System.Windows;
using System.Windows.Controls;
using ClickTrail.Presentation.ViewModels;

namespace ClickTrail.Presentation.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();

        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SettingsViewModel before) before.PropertyChanged -= Vm_PropertyChanged;
            if (e.NewValue is SettingsViewModel now) now.PropertyChanged += Vm_PropertyChanged;
        };
    }

    // Which devices there are is looked up when a list is opened, not before.
    private void MicrophoneBox_Opened(object? sender, EventArgs e) => (DataContext as SettingsViewModel)?.ReadMicrophones();
    private async void CameraBox_Opened(object? sender, EventArgs e) { if (DataContext is SettingsViewModel vm) await vm.ReadCamerasAsync(); }

    // A password box cannot be bound: what is typed goes to the page, and an emptied key empties the box.
    private void HelperKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm) vm.HelperKey = HelperKeyBox.Password;
    }

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.HelperKey) && sender is SettingsViewModel vm && vm.HelperKey != HelperKeyBox.Password) HelperKeyBox.Password = vm.HelperKey;
    }
}
