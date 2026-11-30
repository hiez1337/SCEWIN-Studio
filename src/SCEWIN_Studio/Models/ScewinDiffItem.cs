using CommunityToolkit.Mvvm.ComponentModel;

namespace SCEWIN_Studio.Models;

public partial class ScewinDiffItem : ObservableObject
{
    public string TokenId { get; set; } = string.Empty;
    public string Question { get; set; } = string.Empty;

    [ObservableProperty]
    private string _oldValue = string.Empty;

    [ObservableProperty]
    private string _newValue = string.Empty;

    public string Offset { get; set; } = string.Empty;
    public ScewinToken TokenRef { get; set; } = null!;
}
