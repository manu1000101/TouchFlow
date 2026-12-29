using System.Windows.Controls;
using TouchFlow.UI.ViewModels;

namespace TouchFlow.UI.Views;

public partial class OverviewView : UserControl
{
    public OverviewView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => { if (DataContext is OverviewViewModel vm) Pad.MainAction = vm.MainAction; };
    }
}

public partial class GesturesView : UserControl
{
    public GesturesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not GesturesViewModel vm) return;
            Pad.MainAction = z => vm.MainAction(z);
            // Zone sizes and actions live in plain settings objects, so repaint when the page changes them.
            vm.PropertyChanged += (_, _) => Pad.InvalidateVisual();
        };
        AddHandler(System.Windows.Data.Binding.SourceUpdatedEvent,
            new EventHandler<System.Windows.Data.DataTransferEventArgs>((_, _) => Pad.InvalidateVisual()));
    }
}

public partial class ProfilesView : UserControl { public ProfilesView() => InitializeComponent(); }
public partial class SystemView : UserControl { public SystemView() => InitializeComponent(); }
public partial class SettingsView : UserControl { public SettingsView() => InitializeComponent(); }
public partial class CompatibilityView : UserControl { public CompatibilityView() => InitializeComponent(); }
