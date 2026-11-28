using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoAPP.Models;

public partial class NetworkObservationRow : ObservableObject
{
    private static readonly IBrush OkBackground = new SolidColorBrush(Color.Parse("#18181A"));
    private static readonly IBrush ErrorBackground = new SolidColorBrush(Color.Parse("#2A1515"));
    private static readonly IBrush WarningBackground = new SolidColorBrush(Color.Parse("#2A2410"));
    private static readonly IBrush OkBorder = new SolidColorBrush(Color.Parse("#333333"));
    private static readonly IBrush ErrorBorder = new SolidColorBrush(Color.Parse("#FF5F56"));
    private static readonly IBrush WarningBorder = new SolidColorBrush(Color.Parse("#FFBD2E"));

    [ObservableProperty]
    private string _stationNumber = "";

    /// <summary>Odległość | Kąt poziomy | Kierunek</summary>
    [ObservableProperty]
    private string _observationType = "Odległość";

    [ObservableProperty]
    private string _targetNumber = "";

    /// <summary>Punkt odniesienia (tylko kąt poziomy — celowanie wstecz).</summary>
    [ObservableProperty]
    private string _referenceNumber = "";

    [ObservableProperty]
    private string _value = "";

    [ObservableProperty]
    private string _sigma = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowBackground))]
    [NotifyPropertyChangedFor(nameof(RowBorderBrush))]
    [NotifyPropertyChangedFor(nameof(ShowConsistencyMessage))]
    [NotifyPropertyChangedFor(nameof(ConsistencyForeground))]
    private bool _hasConsistencyError;

    /// <summary>Podejrzenie zamiany kąta lewego/prawego o ~200ᵍ (osnowa).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowBackground))]
    [NotifyPropertyChangedFor(nameof(RowBorderBrush))]
    [NotifyPropertyChangedFor(nameof(ShowConsistencyMessage))]
    [NotifyPropertyChangedFor(nameof(ConsistencyForeground))]
    private bool _hasLpSwapWarning;

    [ObservableProperty]
    private string _consistencyMessage = "";

    public bool ShowConsistencyMessage => HasConsistencyError || HasLpSwapWarning;

    public IBrush ConsistencyForeground =>
        HasConsistencyError ? ErrorBorder :
        HasLpSwapWarning ? WarningBorder :
        OkBorder;

    public IBrush RowBackground =>
        HasConsistencyError ? ErrorBackground :
        HasLpSwapWarning ? WarningBackground :
        OkBackground;

    public IBrush RowBorderBrush =>
        HasConsistencyError ? ErrorBorder :
        HasLpSwapWarning ? WarningBorder :
        OkBorder;

    public bool NeedsReference =>
        string.Equals(ObservationType, "Kąt poziomy", System.StringComparison.Ordinal) ||
        string.Equals(ObservationType, "Horizontal angle", System.StringComparison.Ordinal);
}

public partial class NetworkPointRow : ObservableObject
{
    [ObservableProperty]
    private string _number = "";

    [ObservableProperty]
    private string _approxX = "";

    [ObservableProperty]
    private string _approxY = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FixedLabel))]
    private bool _isFixed;

    /// <summary>Użytkownik ręcznie ustawił stałość (np. GNSS) — zachowaj przy synchronizacji z ciągu.</summary>
    [ObservableProperty]
    private bool _fixedOverride;

    /// <summary>Źródło: ciąg / GNSS / ręczny / obliczony.</summary>
    [ObservableProperty]
    private string _source = "ciąg";

    public string FixedLabel => IsFixed ? "stały" : "";

    [ObservableProperty]
    private string _adjustedX = "";

    [ObservableProperty]
    private string _adjustedY = "";

    [ObservableProperty]
    private string _correctionX = "";

    [ObservableProperty]
    private string _correctionY = "";

    [ObservableProperty]
    private string _computedNote = "";
}
