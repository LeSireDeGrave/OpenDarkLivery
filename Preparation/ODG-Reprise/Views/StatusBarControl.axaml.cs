using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

public partial class StatusBarControl : UserControl
{
    private readonly TextBlock _coordinatesTextBlock;
    private readonly TextBlock _shapeCountTextBlock;
    private readonly TextBlock _buildIdentityTextBlock;
    private readonly TextBlock _copyFeedbackTextBlock;
    private readonly DispatcherTimer _copyFeedbackTimer;

    public StatusBarControl()
    {
        InitializeComponent();
        _coordinatesTextBlock = this.FindControl<TextBlock>("CoordinatesTextBlock")
            ?? throw new InvalidOperationException("CoordinatesTextBlock est introuvable dans le contrôle.");
        _shapeCountTextBlock = this.FindControl<TextBlock>("ShapeCountTextBlock")
            ?? throw new InvalidOperationException("ShapeCountTextBlock est introuvable dans le contrôle.");
        _buildIdentityTextBlock = this.FindControl<TextBlock>("BuildIdentityTextBlock")
            ?? throw new InvalidOperationException("BuildIdentityTextBlock est introuvable dans le contrôle.");
        _copyFeedbackTextBlock = this.FindControl<TextBlock>("BuildIdentityCopyFeedbackTextBlock")
            ?? throw new InvalidOperationException("BuildIdentityCopyFeedbackTextBlock est introuvable dans le contrôle.");
        _buildIdentityTextBlock.Text = BuildIdentity.Current.DisplayText;
        SizeChanged += (_, _) =>
        {
            RefreshLayout();
            _buildIdentityTextBlock.IsVisible = Bounds.Width >= 1000;
            ToolTip.SetTip(this.FindControl<Button>("CopyBuildIdentityButton")!, _buildIdentityTextBlock.Text);
        };
        _copyFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _copyFeedbackTimer.Tick += (_, _) => HideCopyFeedback();
        var copyButton = this.FindControl<Button>("CopyBuildIdentityButton")
            ?? throw new InvalidOperationException("CopyBuildIdentityButton est introuvable dans le contrôle.");
        copyButton.Click += OnCopyBuildIdentityClick;
        RefreshLanguage();
        AttachedToVisualTree+=(_,_)=> { App.LanguageChanged+=RefreshLanguage;RefreshLanguage(); };
        DetachedFromVisualTree+=(_,_)=>App.LanguageChanged-=RefreshLanguage;
        SizeChanged+=(_,_)=>RefreshLanguage();
        LayoutUpdated+=(_,_)=>RefreshLayout();
    }
    private void RefreshLayout()
    {
        var coordinates=this.FindControl<TextBlock>("CoordinatesTextBlock")!;
        var actions=this.FindControl<StackPanel>("DocumentActionsGroup")!;
        var view=this.FindControl<StackPanel>("ViewActionsGroup")!;
        var width=System.Math.Max(0,Bounds.Width-24);
        var sideSpace=(width-actions.DesiredSize.Width)/2;
        var compact=view.DesiredSize.Width+8>sideSpace;
        var narrow=compact&&view.DesiredSize.Width+68>width;
        Grid.SetRow(coordinates,0);Grid.SetRow(actions,compact?1:0);Grid.SetRow(view,narrow?2:0);
        var coordinateWidth=System.Math.Max(0,narrow?width:compact?width-view.DesiredSize.Width-8:sideSpace-8);
        if(System.Math.Abs(coordinates.MaxWidth-coordinateWidth)>.5)coordinates.MaxWidth=coordinateWidth;
    }
    public void RefreshLanguage()
    {
        var button=this.FindControl<Button>("LanguageButton")!;
        var code=this.FindControl<TextBlock>("LanguageCodeText")!;
        code.Text=App.CurrentLanguage.ToUpperInvariant();code.IsVisible=Bounds.Width>=900;
        ToolTip.SetTip(button,"Langue : "+App.GetLanguageDisplayName(App.CurrentLanguage));
        var menu=new MenuFlyout();
        foreach(var language in App.GetAvailableLanguages())
        {
            var item=new MenuItem { Header=App.GetLanguageDisplayName(language),ToggleType=MenuItemToggleType.Radio,IsChecked=language==App.CurrentLanguage };
            item.Click+=(_,_)=>App.SetLanguage(language);menu.Items.Add(item);
        }
        button.Flyout=menu;
    }

    public string? CoordinatesText
    {
        get => _coordinatesTextBlock.Text;
        set => _coordinatesTextBlock.Text = value;
    }

    public string? ShapeCountText
    {
        get => _shapeCountTextBlock.Text;
        set => _shapeCountTextBlock.Text = value;
    }

    public string? ZoomText
    {
        get => this.FindControl<TextBlock>("ShellZoomText")!.Text;
        set => this.FindControl<TextBlock>("ShellZoomText")!.Text = value;
    }

    public string? BuildIdentityText => _buildIdentityTextBlock.Text;
    // Layout slot: callers append file actions after the existing Save button.
    public Controls FileActions => this.FindControl<StackPanel>("FileActionsGroup")!.Children;
    public void SetSaveState(System.Windows.Input.ICommand command, bool dirty)
    {
        var button = this.FindControl<Button>("SaveButton")!;
        button.Command = command;
        button.Classes.Set("dirty", dirty);
        button.Opacity = dirty ? 1 : .55;
    }

    internal static async Task<bool> TryCopyBuildIdentityAsync(
        string reference,
        Func<Func<Task<bool>>, Task<bool>> invokeOnUiThread,
        Func<Func<string, Task>?> clipboardWriterProvider)
    {
        ArgumentNullException.ThrowIfNull(invokeOnUiThread);
        ArgumentNullException.ThrowIfNull(clipboardWriterProvider);
        try
        {
            return await invokeOnUiThread(async () =>
            {
                var writeTextAsync = clipboardWriterProvider();
                if (writeTextAsync == null) return false;
                await writeTextAsync(reference ?? string.Empty);
                return true;
            });
        }
        catch
        {
            return false;
        }
    }

    private async void OnCopyBuildIdentityClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        await CopyBuildIdentityAsync();

    private async Task CopyBuildIdentityAsync()
    {
        var reference = _buildIdentityTextBlock.Text ?? BuildIdentity.Current.DisplayText;
        var copied = await TryCopyBuildIdentityAsync(
            reference,
            action => Dispatcher.UIThread.InvokeAsync(action),
            () => TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard
                ? text => clipboard.SetTextAsync(text)
                : null);
        ShowCopyFeedback(copied);
    }

    private void ShowCopyFeedback(bool copied)
    {
        _copyFeedbackTextBlock.Text = CopyFeedbackText(copied);
        _copyFeedbackTextBlock.IsVisible = true;
        _copyFeedbackTimer.Stop();
        _copyFeedbackTimer.Start();
    }

    internal static string CopyFeedbackText(bool copied) =>
        copied ? "Référence copiée" : "Copie impossible";

    private void HideCopyFeedback()
    {
        _copyFeedbackTimer.Stop();
        _copyFeedbackTextBlock.IsVisible = false;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
