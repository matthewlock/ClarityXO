// ClarityXO -- Main window code-behind
//
// All controls are on one surface: global toggle, device info, side-by-side
// hearing profile panels (left ear | right ear), strength, and balance.
// Profile changes are applied live — no separate dialog or Save button.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Effects;
using ClarityXO.Tray.Interop;
using ClarityXO.Tray.Models;
using ClarityXO.Tray.Services;
using Serilog;
using WpfBrush       = System.Windows.Media.Brush;
using WpfColor       = System.Windows.Media.Color;
using WpfColors      = System.Windows.Media.Colors;
using WpfHorzAlign   = System.Windows.HorizontalAlignment;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfRectangle   = System.Windows.Shapes.Rectangle;
using WpfSolidBrush  = System.Windows.Media.SolidColorBrush;

namespace ClarityXO.Tray;

public partial class MainWindow : Window
{
    private static readonly string[] FreqLabels =
        { "250", "500", "750", "1000", "1500", "2000", "3000", "4000", "6000", "8000" };

    // Threshold-relative meter colors: green (inaudible) → yellow (near threshold) → red (above threshold)
    private static readonly WpfColor ColorGreen  = WpfColor.FromRgb(0x2E, 0xCC, 0x71);
    private static readonly WpfColor ColorYellow = WpfColor.FromRgb(0xF1, 0xC4, 0x0F);
    private static readonly WpfColor ColorRed    = WpfColor.FromRgb(0xE7, 0x4C, 0x3C);

    private readonly SettingsManager          _settings;
    private readonly CorrectionController     _controller;
    private readonly SpectrumAnalyzerService  _analyzer;
    private readonly ILogger                  _log;
    private bool _updatingUi;

    private readonly Slider[]    _leftSliders  = new Slider[10];
    private readonly Slider[]    _rightSliders = new Slider[10];
    private readonly TextBlock[] _leftValues   = new TextBlock[10];
    private readonly TextBlock[] _rightValues  = new TextBlock[10];

    // Spectrum meter overlay — one rectangle + brush per band per ear
    private readonly WpfRectangle[]  _leftMeters           = new WpfRectangle[10];
    private readonly WpfRectangle[]  _rightMeters          = new WpfRectangle[10];
    private readonly WpfSolidBrush[] _leftBrushes          = new WpfSolidBrush[10];
    private readonly WpfSolidBrush[] _rightBrushes         = new WpfSolidBrush[10];
    private readonly Grid[]          _leftMeterContainers  = new Grid[10];
    private readonly Grid[]          _rightMeterContainers = new Grid[10];

    public MainWindow(SettingsManager settings, CorrectionController controller,
                      SpectrumAnalyzerService analyzer, ILogger logger)
    {
        _settings   = settings;
        _controller = controller;
        _analyzer   = analyzer;
        _log        = logger.ForContext<MainWindow>();

        InitializeComponent();
        BuildBandRows();

        _settings.SettingsChanged  += OnSettingsChanged;
        _analyzer.LevelsUpdated    += OnLevelsUpdated;
        Loaded += (_, _) => RefreshUi();
    }

    private void RefreshUi()
    {
        _updatingUi = true;
        try
        {
            var s = _settings.Current;

            GlobalToggle.IsChecked = s.CorrectionEnabled;
            CorrectionStatusText.Text = s.CorrectionEnabled ? "On" : "Off";

            CorrectionContent.IsEnabled = s.CorrectionEnabled;
            CorrectionContent.Opacity   = s.CorrectionEnabled ? 1.0 : 0.38;
            CorrectionContent.Effect    = s.CorrectionEnabled ? null
                                              : new BlurEffect { Radius = 1.5, RenderingBias = RenderingBias.Performance };

            StrengthSlider.Value = (s.Strength - 1.0f) * 100f;
            StrengthValueText.Text = FormatStrength(s.Strength);

            BalanceSlider.Value = s.BalanceDb;
            BalanceValueText.Text = FormatBalance(s.BalanceDb);

            var leftBands  = s.Profile.Left.GetClampedBands();
            var rightBands = s.Profile.Right.GetClampedBands();
            for (int i = 0; i < 10; i++)
            {
                _leftSliders[i].Value  = leftBands[i];
                _leftValues[i].Text    = $"{(int)leftBands[i]}";
                _rightSliders[i].Value = rightBands[i];
                _rightValues[i].Text   = $"{(int)rightBands[i]}";
            }
        }
        finally
        {
            _updatingUi = false;
        }
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        Dispatcher.Invoke(RefreshUi);
    }

    // --- Spectrum meter update ---

    private void OnLevelsUpdated(float[] leftDb, float[] rightDb)
    {
        var leftThresh  = _settings.Current.Profile.Left.GetClampedBands();
        var rightThresh = _settings.Current.Profile.Right.GetClampedBands();

        for (int i = 0; i < 10; i++)
        {
            UpdateMeter(_leftMeters[i],  _leftBrushes[i],  _leftMeterContainers[i],  leftDb[i],  leftThresh[i]);
            UpdateMeter(_rightMeters[i], _rightBrushes[i], _rightMeterContainers[i], rightDb[i], rightThresh[i]);
        }
    }

    private static void UpdateMeter(WpfRectangle rect, WpfSolidBrush brush, Grid container,
                                     float levelDb, float thresholdDbHl)
    {
        float fraction = Math.Clamp((levelDb + 60f) / 60f, 0f, 1f);
        rect.Height = container.ActualHeight * fraction;
        brush.Color = LevelToColor(levelDb, thresholdDbHl);
    }

    private static WpfColor LevelToColor(float levelDb, float thresholdDbHl)
    {
        // margin > 0 means the signal is audible to the user at this band
        float margin = (levelDb + SpectrumAnalyzerService.FullScaleSpl) - thresholdDbHl;

        if (margin <= 0f)  return ColorRed;
        if (margin >= 20f) return ColorGreen;
        if (margin <= 10f) return LerpColor(ColorRed,    ColorYellow, margin / 10f);

        return LerpColor(ColorYellow, ColorGreen, (margin - 10f) / 10f);
    }

    private static WpfColor LerpColor(WpfColor a, WpfColor b, float t) =>
        WpfColor.FromRgb(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));

    // --- Event handlers ---

    private void GlobalToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingUi) return;
        _controller.ToggleCorrection();
    }

    private void StrengthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingUi) return;
        var strength = ((float)StrengthSlider.Value + 100f) / 100f;
        _controller.SetStrength(strength);
        StrengthValueText.Text = FormatStrength(strength);
    }

    private void BalanceSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingUi) return;
        var balance = (float)BalanceSlider.Value;
        _controller.SetBalance(balance);
        BalanceValueText.Text = FormatBalance(balance);
    }

    private void SoundSettingsLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Failed to open Windows Sound Settings");
        }
    }

    // --- Band columns (audiogram-style vertical sliders) ---

    private void BuildBandRows()
    {
        var secondaryBrush = (WpfBrush)FindResource("TextSecondaryBrush");

        for (int i = 0; i < FreqLabels.Length; i++)
        {
            int idx = i;
            LeftBandPanel.Children.Add(BuildBandColumn(idx, secondaryBrush, isLeft: true));
            RightBandPanel.Children.Add(BuildBandColumn(idx, secondaryBrush, isLeft: false));
        }
    }

    private Grid BuildBandColumn(int idx, WpfBrush secondaryBrush, bool isLeft)
    {
        // Layout: freq label (top) | slider + meter overlay (middle, fills) | dB value (bottom).
        // Slider has 0 at top and 110 at bottom — matches the orientation of a clinical audiogram.
        var col = new Grid { Margin = new Thickness(0) };
        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var freqLabel = new TextBlock
        {
            Text = FreqLabels[idx],
            FontSize = 11,
            Foreground = secondaryBrush,
            HorizontalAlignment = WpfHorzAlign.Center,
            Margin = new Thickness(0, 0, 0, 4),
        };
        Grid.SetRow(freqLabel, 0);
        col.Children.Add(freqLabel);

        var slider = new Slider
        {
            Orientation         = WpfOrientation.Vertical,
            IsDirectionReversed = true,   // 0 at top, 110 at bottom (audiogram convention)
            Minimum             = 0,
            Maximum             = SharedConstants.MaxBandDbHl,
            TickFrequency       = SharedConstants.BandStepDb,
            IsSnapToTickEnabled = true,
            HorizontalAlignment = WpfHorzAlign.Center,
            VerticalAlignment   = VerticalAlignment.Stretch,
            Margin              = new Thickness(0, 2, 0, 6),
            Style               = (Style)FindResource(isLeft ? "LeftEarSliderStyle" : "RightEarSliderStyle"),
        };

        // Spectrum meter bar — overlaid behind the slider in the same grid cell.
        // Rectangle grows from the bottom; color encodes threshold-relative level.
        var meterBrush = new WpfSolidBrush(WpfColors.Transparent);
        var meterRect  = new WpfRectangle
        {
            Width               = 10,
            Height              = 0,
            VerticalAlignment   = VerticalAlignment.Bottom,
            HorizontalAlignment = WpfHorzAlign.Center,
            Opacity             = 0.65,
            Fill                = meterBrush,
        };

        // Inner container: meter (z=0) sits behind slider (z=1) in the same cell
        var container = new Grid();
        container.Children.Add(meterRect);
        container.Children.Add(slider);
        Grid.SetRow(container, 1);
        col.Children.Add(container);

        var valueText = new TextBlock
        {
            Text                = "0",
            FontSize            = 11,
            HorizontalAlignment = WpfHorzAlign.Center,
        };
        Grid.SetRow(valueText, 2);
        col.Children.Add(valueText);

        if (isLeft)
        {
            _leftSliders[idx]           = slider;
            _leftValues[idx]            = valueText;
            _leftMeters[idx]            = meterRect;
            _leftBrushes[idx]           = meterBrush;
            _leftMeterContainers[idx]   = container;
            slider.ValueChanged += (_, e) => { _leftValues[idx].Text  = $"{(int)e.NewValue}"; SaveProfile(); };
        }
        else
        {
            _rightSliders[idx]          = slider;
            _rightValues[idx]           = valueText;
            _rightMeters[idx]           = meterRect;
            _rightBrushes[idx]          = meterBrush;
            _rightMeterContainers[idx]  = container;
            slider.ValueChanged += (_, e) => { _rightValues[idx].Text = $"{(int)e.NewValue}"; SaveProfile(); };
        }

        return col;
    }

    // --- Profile persistence ---

    private void SaveProfile()
    {
        if (_updatingUi) return;
        _settings.Update(s =>
        {
            var leftBands  = new float[10];
            var rightBands = new float[10];
            for (int i = 0; i < 10; i++)
            {
                leftBands[i]  = (float)_leftSliders[i].Value;
                rightBands[i] = (float)_rightSliders[i].Value;
            }
            s.Profile.Left.Bands  = leftBands;
            s.Profile.Right.Bands = rightBands;
        });
    }

    // --- Helpers ---

    private static string FormatStrength(float strength)
    {
        int pct = (int)Math.Round((strength - 1.0f) * 100f);
        if (pct == 0) return "Standard";
        return pct > 0 ? $"+{pct}%" : $"{pct}%";
    }

    private static string FormatBalance(float db)
    {
        if (Math.Abs(db) < 0.25f) return "Center";
        return db < 0 ? $"L {Math.Abs(db):F1} dB" : $"R {db:F1} dB";
    }

    protected override void OnClosed(EventArgs e)
    {
        _settings.SettingsChanged -= OnSettingsChanged;
        _analyzer.LevelsUpdated   -= OnLevelsUpdated;
        base.OnClosed(e);
    }
}
