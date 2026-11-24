// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class DynamicArrayPanelControl : UserControl
{
    private readonly Dictionary<string, NumericStepperControl> _fields = new();
    private readonly Dictionary<string, Control> _rows = new();
    private readonly TextBlock _count = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _warning = new() { Name="RepeatWarnings",TextWrapping=TextWrapping.Wrap };
    private readonly TextBlock _information = new() { Name="RepeatInformation",TextWrapping=TextWrapping.Wrap };
    private readonly ComboBox _mode, _direction, _orientation;
    private DynamicArrayShape? _array;
    private bool _updating;
    private readonly Action<DynamicArrayParameters, string> _change;
    internal DynamicArrayPanelControl(Action<DynamicArrayParameters, string> change, System.Windows.Input.ICommand create, System.Windows.Input.ICommand independent,
        System.Windows.Input.ICommand placeCentre,System.Windows.Input.ICommand centreSource,System.Windows.Input.ICommand adjustRadius)
    {
        _change = change;
        var body = new StackPanel { Margin = new Thickness(12), Spacing = 10 };
        var title = WindowUx.Label("DynamicArray.Title"); title.FontSize = 16; body.Children.Add(title);
        var createButton = WindowUx.Action("DynamicArray.Create"); createButton.Name = "CreateDynamicRepeatButton";
        createButton.Command = create; body.Children.Add(createButton);
        body.Children.Add(WindowUx.Label("DynamicArray.Help"));
        ComboBox Choice(string key, params string[] options)
        {
            var row = new StackPanel { Spacing = 3 };
            row.Children.Add(WindowUx.Label("DynamicArray." + key));
            var combo = new ComboBox { Name = "Array" + key, HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var option in options) combo.Items.Add(WindowUx.Label("DynamicArray." + option));
            row.Children.Add(combo); body.Children.Add(row); _rows[key] = row;
            return combo;
        }
        _mode = Choice("Mode", "Grid", "Circular");
        _direction = Choice("Direction", "Clockwise", "CounterClockwise");
        _orientation = Choice("Orientation", "KeepOrientation", "FollowRotation");
        ((StackPanel)_rows["Orientation"]).Children.Add(new ContextHelpButton { Name="RepeatOrientationHelp",HelpKey="DynamicArray.OrientationHelp" });
        var actions=new StackPanel { Spacing=6 };_rows["CircularActions"]=actions;body.Children.Add(actions);
        foreach(var (key,command) in new[]{("PlaceCentre",placeCentre),("CentreSource",centreSource),("AdjustRadius",adjustRadius)})
        {var button=WindowUx.Action("DynamicArray."+key,"Repeat"+key);button.Command=command;actions.Children.Add(button);}
        _mode.SelectionChanged += (_, _) => ChangedChoice("Mode");
        _direction.SelectionChanged += (_, _) => ChangedChoice("Direction");
        _orientation.SelectionChanged += (_, _) => ChangedChoice("Orientation");
        foreach (var key in new[] { "Columns", "Rows", "GapX", "GapY", "TotalX", "TotalY", "InstanceCount", "Radius", "StartAngle", "TotalAngle", "CentreX", "CentreY" })
        {
            var row = new StackPanel { Spacing = 3 };
            row.Children.Add(WindowUx.Label("DynamicArray." + key));
            var count = key is "Columns" or "Rows" or "InstanceCount";
            var signed = key is "StartAngle" or "CentreX" or "CentreY";
            var field = new NumericStepperControl { Name = "Array" + key, Minimum = count ? 1 : signed ? -1_000_000 : key == "TotalAngle" ? .001 : 0,
                Maximum = count ? int.MaxValue : key == "TotalAngle" ? 360 : 1_000_000, Step = 1,
                Unit = count ? "" : key is "StartAngle" or "TotalAngle" ? "°" : "mm", HorizontalAlignment = HorizontalAlignment.Stretch };
            _fields[key] = field; _rows[key] = row;
            field.PropertyChanged += (_, e) => { if (e.Property == NumericStepperControl.TextProperty) Changed(key, field.Text); };
            row.Children.Add(field); body.Children.Add(row);
        }
        body.Children.Add(WindowUx.Label("DynamicArray.Count")); body.Children.Add(_count);
        body.Children.Add(_error);
        _warning.Bind(TextBlock.ForegroundProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("AccentBrush"));
        _error.Bind(TextBlock.ForegroundProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ErrorBrush"));
        body.Children.Add(_warning);body.Children.Add(_information);
        var radiusHelp=new ContextHelpButton { Name="RepeatRadiusHelp",HelpKey="DynamicArray.RadiusHelp" };actions.Children.Add(radiusHelp);
        var convert = WindowUx.Action("DynamicArray.Independent"); convert.Command = independent; body.Children.Add(convert);
        Content = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        SetArray(null);
    }
    internal void SetError(string message) => _error.Text = message;
    internal void SetPlacementPending(bool pending) => _information.Text = pending ? WindowUx.Text("DynamicArray.PlaceCentreHint") : "";
    internal void SetWarnings(DynamicRepeatOccupancy.Result? result)
    {
        _warning.Text=string.Join("\n",new[]{result?.Outside==true?WindowUx.Text("DynamicArray.Outside"):"",result?.Overlap==true?WindowUx.Text("DynamicArray.Overlap"):""}.Where(s=>s.Length>0));
        if(result?.Complete==false)_information.Text=WindowUx.Text("DynamicArray.AnalysisLimited");
        else if(_information.Text==WindowUx.Text("DynamicArray.AnalysisLimited"))_information.Text="";
    }
    internal void SetArray(DynamicArrayShape? array, bool preserveError = false)
    {
        _array = array; _updating = true;
        try
        {
            var circular = array?.Parameters.Mode == DynamicRepeatMode.Circular;
            foreach (var (key,row) in _rows) row.IsVisible = key == "Mode" || (circular
                ? key is "CircularActions" or "Direction" or "Orientation" or "InstanceCount" or "Radius" or "StartAngle" or "TotalAngle" or "CentreX" or "CentreY"
                : key is "Columns" or "Rows" or "GapX" or "GapY" or "TotalX" or "TotalY");
            foreach (var field in _fields.Values) field.IsEnabled = array != null && !array.IsLocked;
            foreach (var choice in new[] { _mode, _direction, _orientation }) choice.IsEnabled = array != null && !array.IsLocked;
            _mode.SelectedIndex = circular ? 1 : 0;
            if (!preserveError) _error.Text = "";
            _count.Text = array?.Parameters.Occurrences.ToString(CultureInfo.CurrentCulture) ?? "";
            if (array == null) return;
            var p = array.Parameters;
            _direction.SelectedIndex = p.Clockwise ? 0 : 1; _orientation.SelectedIndex = p.FollowRotation ? 1 : 0;
            _fields["TotalX"].IsEnabled = !array.IsLocked && p.Columns > 1;
            _fields["TotalY"].IsEnabled = !array.IsLocked && p.Rows > 1;
            var values = new Dictionary<string, double> { ["Columns"] = p.Columns, ["Rows"] = p.Rows,
                ["GapX"] = p.GapX, ["GapY"] = p.GapY, ["TotalX"] = array.TotalX, ["TotalY"] = array.TotalY,
                ["InstanceCount"] = p.InstanceCount, ["Radius"] = p.Radius, ["StartAngle"] = p.StartAngle, ["TotalAngle"] = p.TotalAngle,
                ["CentreX"] = array.CircleCentre.X, ["CentreY"] = array.CircleCentre.Y };
            foreach (var (key, field) in _fields) field.Text = values[key].ToString("0.###", CultureInfo.CurrentCulture);
        }
        finally { _updating = false; }
    }
    private void ChangedChoice(string key)
    {
        if (_updating || _array == null) return;
        var p = _array.Parameters;
        var candidate = key switch
        {
            "Mode" => p with { Mode = _mode.SelectedIndex == 1 ? DynamicRepeatMode.Circular : DynamicRepeatMode.Grid, CentreX = null, CentreY = null },
            "Direction" => p with { Clockwise = _direction.SelectedIndex == 0 },
            _ => p with { FollowRotation = _orientation.SelectedIndex == 1 }
        };
        _change(candidate,key);
    }
    private void Changed(string key, string? text)
    {
        if (_updating || _array == null || !double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) || !double.IsFinite(value)) return;
        var p = _array.Parameters;
        if (key is "Columns" or "Rows" or "InstanceCount" && (value < 1 || value > int.MaxValue || value != Math.Truncate(value))) return;
        var candidate = key switch
        {
            "Columns" => p with { Columns = (int)value }, "Rows" => p with { Rows = (int)value },
            "GapX" => p with { GapX = value }, "GapY" => p with { GapY = value },
            "TotalX" when p.Columns > 1 => p with { GapX = (value - _array.SourceBounds.Width * p.Columns) / (p.Columns - 1) },
            "TotalY" when p.Rows > 1 => p with { GapY = (value - _array.SourceBounds.Height * p.Rows) / (p.Rows - 1) },
            "InstanceCount" => p with { InstanceCount = (int)value }, "Radius" => p with { Radius = value },
            "StartAngle" => p with { StartAngle = value }, "TotalAngle" => p with { TotalAngle = value },
            "CentreX" => p with { CentreX = value }, "CentreY" => p with { CentreY = value },
            _ => p
        };
        if (candidate.GapX < 0 || candidate.GapY < 0) { SetArray(_array); return; }
        _change(candidate, key);
    }
}
