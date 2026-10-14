using CommunityToolkit.Mvvm.ComponentModel;

namespace Upsilon.Apps.Passkey.GUI.Avalonia.ViewModels;

internal sealed partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial string Greeting { get; set; } = "Welcome to Avalonia!";
}
