using ApexCharts;

namespace TrustFinance.App.Components.Shared;

/// <summary>
/// The colours of one theme, in concrete hex, and the single place they are written down.
/// ApexCharts draws to SVG attributes and cannot read CSS variables, so the charts need
/// real values; the page needs the same values as custom properties. Rather than keeping
/// two lists in step, the stylesheet's <c>:root</c> block is generated from this one by
/// <see cref="CssTokens"/> and emitted in the document head.
///
/// The values follow Apple's system colours (systemBlue, systemGreen, systemRed, the
/// grouped backgrounds and separators), so the app reads like Wallet or Stocks. Where a
/// system colour is too light to pass WCAG AA as small text, there are two tokens: the
/// vivid one for fills and chart marks, and a darker (light theme) or lighter (dark
/// theme) "strong" one for text. Income is green and expense red, as in Stocks; the
/// +/− sign on every amount carries the meaning for anyone the colour fails.
/// </summary>
public sealed record ChartPalette
{
    /// <summary>Grouped background behind the cards (systemGroupedBackground).</summary>
    public required string Page { get; init; }
    /// <summary>Cards and grouped rows (secondarySystemGroupedBackground).</summary>
    public required string Surface { get; init; }
    /// <summary>Raised surfaces over a card: popovers, the selected segment of a segmented control.</summary>
    public required string Elevated { get; init; }
    /// <summary>Translucent sidebar and toolbar material; blurred over what scrolls beneath.</summary>
    public required string Material { get; init; }
    /// <summary>Input wells, segmented-control tracks, progress tracks (tertiarySystemFill).</summary>
    public required string Fill { get; init; }
    /// <summary>Selected row in the sidebar, like Finder's selection pill.</summary>
    public required string Selection { get; init; }
    public required string TextPrimary { get; init; }
    public required string Secondary { get; init; }
    public required string Muted { get; init; }
    public required string Grid { get; init; }
    public required string Axis { get; init; }
    /// <summary>Hairline separator.</summary>
    public required string Border { get; init; }
    public required string HoverWash { get; init; }
    /// <summary>Card shadow: barely there in light, none in dark, where surfaces separate by tone.</summary>
    public required string Shadow { get; init; }
    /// <summary>Tint colour: buttons, focus rings, the active control.</summary>
    public required string Accent { get; init; }
    /// <summary>The tint as text (links, tinted buttons): AA on both page and card.</summary>
    public required string AccentStrong { get; init; }
    /// <summary>Income as a fill or chart mark.</summary>
    public required string Income { get; init; }
    /// <summary>Income as text.</summary>
    public required string IncomeStrong { get; init; }
    /// <summary>Expense as a fill (badges, bars, the notification dot).</summary>
    public required string Expense { get; init; }
    /// <summary>Expense as text.</summary>
    public required string ExpenseStrong { get; init; }
    public required string Warning { get; init; }
    public required bool Dark { get; init; }

    /// <summary>
    /// Series colours for charts with no inherent order, such as the allocation donut.
    /// Drawn from Apple's system hues, then nudged until the dataviz palette validator
    /// passed every check against the card surface: lightness band, chroma floor,
    /// adjacent-pair separation under protan/deutan/tritan simulation, and 3:1 against
    /// the surface. Green and pink are kept apart because they collapse under
    /// deuteranopia. Order matters; assign in sequence, never cycle.
    /// </summary>
    public required IReadOnlyList<string> Categorical { get; init; }

    public static readonly ChartPalette Light = new()
    {
        Page = "#f2f2f7",
        Surface = "#ffffff",
        Elevated = "#ffffff",
        Material = "rgba(236, 236, 241, 0.72)",
        Fill = "rgba(118, 118, 128, 0.12)",
        Selection = "rgba(0, 0, 0, 0.08)",
        TextPrimary = "#000000",
        Secondary = "#3c3c43",
        Muted = "#6e6e73",
        Grid = "#e5e5ea",
        Axis = "#c7c7cc",
        Border = "rgba(60, 60, 67, 0.16)",
        HoverWash = "rgba(120, 120, 128, 0.08)",
        Shadow = "0 1px 2px rgba(0, 0, 0, 0.04), 0 4px 14px rgba(0, 0, 0, 0.04)",
        Accent = "#007aff",
        AccentStrong = "#0066cc",
        Income = "#34c759",
        IncomeStrong = "#1f7a35",
        Expense = "#ff3b30",
        ExpenseStrong = "#d70015",
        Warning = "#ff9500",
        Dark = false,
        Categorical = ["#007aff", "#d97a00", "#af52de", "#2e9e68", "#5856d6", "#d9466b"]
    };

    public static readonly ChartPalette DarkTheme = new()
    {
        Page = "#000000",
        Surface = "#1c1c1e",
        Elevated = "#2c2c2e",
        Material = "rgba(30, 30, 32, 0.72)",
        Fill = "rgba(118, 118, 128, 0.24)",
        Selection = "rgba(255, 255, 255, 0.1)",
        TextPrimary = "#ffffff",
        Secondary = "#aeaeb2",
        Muted = "#98989d",
        Grid = "#38383a",
        Axis = "#48484a",
        Border = "rgba(84, 84, 88, 0.6)",
        HoverWash = "rgba(120, 120, 128, 0.16)",
        Shadow = "none",
        Accent = "#0a84ff",
        AccentStrong = "#409cff",
        Income = "#30d158",
        IncomeStrong = "#30d158",
        Expense = "#ff453a",
        ExpenseStrong = "#ff6961",
        Warning = "#ff9f0a",
        Dark = true,
        Categorical = ["#0a84ff", "#db860a", "#bf5af2", "#25a84a", "#6e6cf0", "#ee5577"]
    };

    public static ChartPalette For(bool dark) => dark ? DarkTheme : Light;

    /// <summary>
    /// Both themes as CSS custom properties, for a &lt;style&gt; block in the head. Dark is an
    /// explicit choice stamped on &lt;html&gt; by theme.js, not a system preference, so the
    /// override follows the attribute rather than a media query.
    /// </summary>
    public static string CssTokens() =>
        Light.CssBlock(":root") + Environment.NewLine + Environment.NewLine +
        DarkTheme.CssBlock(":root[data-theme=\"dark\"]");

    // --series-1 and --series-1-strong are the accent. App.razor layers the user's chosen
    // accent over exactly those two names, so anything tinted in app.css derives from them.
    private string CssBlock(string selector) => $$"""
        {{selector}} {
          color-scheme: {{(Dark ? "dark" : "light")}};

          --page: {{Page}};
          --surface-1: {{Surface}};
          --surface-2: {{Elevated}};
          --material: {{Material}};
          --fill: {{Fill}};
          --selection: {{Selection}};
          --text-primary: {{TextPrimary}};
          --text-secondary: {{Secondary}};
          --text-muted: {{Muted}};
          --grid: {{Grid}};
          --axis: {{Axis}};
          --border: {{Border}};
          --hover-wash: {{HoverWash}};
          --shadow-card: {{Shadow}};

          --series-1: {{Accent}};
          --series-1-strong: {{AccentStrong}};
          --danger: {{ExpenseStrong}};
          --danger-fill: {{Expense}};
          --warning: {{Warning}};

          --color-income: {{IncomeStrong}};
          --color-income-fill: {{Income}};
          --color-expense: {{ExpenseStrong}};
          --color-expense-fill: {{Expense}};
        }
        """;

    public const string CurrencyFormatter =
        "function (v) { return new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' }).format(v); }";

    public const string CompactCurrencyFormatter =
        "function (v) { return new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL', notation: 'compact', maximumFractionDigits: 1 }).format(v); }";

    /// <summary>Shared chrome: no toolbar, no animation on a page that re-renders, theme-aware text and grid.</summary>
    public ApexChartOptions<T> BaseOptions<T>() where T : class => new()
    {
        Chart = new Chart
        {
            Toolbar = new Toolbar { Show = false },
            Background = "transparent",
            Animations = new Animations { Enabled = false },
            FontFamily = "inherit",
            ForeColor = Muted
        },
        Theme = new Theme { Mode = Dark ? Mode.Dark : Mode.Light },
        Grid = new Grid
        {
            BorderColor = Grid,
            StrokeDashArray = 0,
            Xaxis = new GridXAxis { Lines = new Lines { Show = false } }
        },
        DataLabels = new DataLabels { Enabled = false },
        Tooltip = new Tooltip
        {
            Theme = Dark ? Mode.Dark : Mode.Light,
            Y = new TooltipY { Formatter = CurrencyFormatter }
        },
        States = new States
        {
            Hover = new StatesHover { Filter = new StatesFilter { Type = StatesFilterType.none } },
            Active = new StatesActive { Filter = new StatesFilter { Type = StatesFilterType.none } }
        }
    };
}
