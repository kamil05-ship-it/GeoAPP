using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel
{

    // ========== Trasowanie ==========
    private bool _isTrasowanieWindowOpen;
    public bool IsTrasowanieWindowOpen
    {
        get => _isTrasowanieWindowOpen;
        private set
        {
            if (!SetProperty(ref _isTrasowanieWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsTrasowanieWindowVisible));
            OnPropertyChanged(nameof(IsTrasowanieTaskbarVisible));
        }
    }
    public bool IsTrasowanieWindowVisible => IsTrasowanieWindowOpen && !IsTrasowanieWindowMinimized;
    public bool IsTrasowanieTaskbarVisible => IsTrasowanieWindowOpen && IsTrasowanieWindowMinimized;
    private bool _isTrasowanieWindowMinimized;
    public bool IsTrasowanieWindowMinimized
    {
        get => _isTrasowanieWindowMinimized;
        set
        {
            if (!SetProperty(ref _isTrasowanieWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsTrasowanieWindowVisible));
            OnPropertyChanged(nameof(IsTrasowanieTaskbarVisible));
        }
    }
    private bool _isTrasowanieWindowMaximized;
    public bool IsTrasowanieWindowMaximized
    {
        get => _isTrasowanieWindowMaximized;
        set
        {
            if (!SetProperty(ref _isTrasowanieWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsTrasowanieResizeGripVisible));
        }
    }
    public bool IsTrasowanieResizeGripVisible => !IsTrasowanieWindowMaximized;
    public string TrasowanieWindowTitle => LocalizationService.Translate("Trasowanie");

    public void OpenTrasowanieWindow()
    {
        IsTrasowanieWindowMinimized = false;
        IsTrasowanieWindowMaximized = false;
        IsTrasowanieWindowOpen = true;
        OnTrasowanieOpened();
    }
    public void CloseTrasowanieWindow()
    {
        IsTrasowanieWindowOpen = false;
        IsTrasowanieWindowMinimized = false;
        IsTrasowanieWindowMaximized = false;
    }
    public void MinimizeTrasowanieWindow()
    {
        if (!IsTrasowanieWindowOpen) return;
        IsTrasowanieWindowMinimized = true;
        IsTrasowanieWindowMaximized = false;
    }
    public void RestoreTrasowanieWindow()
    {
        if (!IsTrasowanieWindowOpen) return;
        IsTrasowanieWindowMinimized = false;
    }

    // ========== Porównanie zbiorów współrzędnych ==========
    private bool _isPorownanieZbiorowWindowOpen;
    public bool IsPorownanieZbiorowWindowOpen
    {
        get => _isPorownanieZbiorowWindowOpen;
        private set
        {
            if (!SetProperty(ref _isPorownanieZbiorowWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsPorownanieZbiorowWindowVisible));
            OnPropertyChanged(nameof(IsPorownanieZbiorowTaskbarVisible));
        }
    }
    public bool IsPorownanieZbiorowWindowVisible => IsPorownanieZbiorowWindowOpen && !IsPorownanieZbiorowWindowMinimized;
    public bool IsPorownanieZbiorowTaskbarVisible => IsPorownanieZbiorowWindowOpen && IsPorownanieZbiorowWindowMinimized;
    private bool _isPorownanieZbiorowWindowMinimized;
    public bool IsPorownanieZbiorowWindowMinimized
    {
        get => _isPorownanieZbiorowWindowMinimized;
        set
        {
            if (!SetProperty(ref _isPorownanieZbiorowWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsPorownanieZbiorowWindowVisible));
            OnPropertyChanged(nameof(IsPorownanieZbiorowTaskbarVisible));
        }
    }
    private bool _isPorownanieZbiorowWindowMaximized;
    public bool IsPorownanieZbiorowWindowMaximized
    {
        get => _isPorownanieZbiorowWindowMaximized;
        set
        {
            if (!SetProperty(ref _isPorownanieZbiorowWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsPorownanieZbiorowResizeGripVisible));
        }
    }
    public bool IsPorownanieZbiorowResizeGripVisible => !IsPorownanieZbiorowWindowMaximized;
    public string PorownanieZbiorowWindowTitle => LocalizationService.Translate("Porównanie zbiorów współrzędnych");

    public void OpenPorownanieZbiorowWindow()
    {
        IsPorownanieZbiorowWindowMinimized = false;
        IsPorownanieZbiorowWindowMaximized = false;
        IsPorownanieZbiorowWindowOpen = true;
        OnPorownanieZbiorowOpened();
    }
    public void ClosePorownanieZbiorowWindow()
    {
        IsPorownanieZbiorowWindowOpen = false;
        IsPorownanieZbiorowWindowMinimized = false;
        IsPorownanieZbiorowWindowMaximized = false;
    }
    public void MinimizePorownanieZbiorowWindow()
    {
        if (!IsPorownanieZbiorowWindowOpen) return;
        IsPorownanieZbiorowWindowMinimized = true;
        IsPorownanieZbiorowWindowMaximized = false;
    }
    public void RestorePorownanieZbiorowWindow()
    {
        if (!IsPorownanieZbiorowWindowOpen) return;
        IsPorownanieZbiorowWindowMinimized = false;
    }

    // ========== Raporty i operaty ==========
    private bool _isRaportyOperatyWindowOpen;
    public bool IsRaportyOperatyWindowOpen
    {
        get => _isRaportyOperatyWindowOpen;
        private set
        {
            if (!SetProperty(ref _isRaportyOperatyWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsRaportyOperatyWindowVisible));
            OnPropertyChanged(nameof(IsRaportyOperatyTaskbarVisible));
        }
    }
    public bool IsRaportyOperatyWindowVisible => IsRaportyOperatyWindowOpen && !IsRaportyOperatyWindowMinimized;
    public bool IsRaportyOperatyTaskbarVisible => IsRaportyOperatyWindowOpen && IsRaportyOperatyWindowMinimized;
    private bool _isRaportyOperatyWindowMinimized;
    public bool IsRaportyOperatyWindowMinimized
    {
        get => _isRaportyOperatyWindowMinimized;
        set
        {
            if (!SetProperty(ref _isRaportyOperatyWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsRaportyOperatyWindowVisible));
            OnPropertyChanged(nameof(IsRaportyOperatyTaskbarVisible));
        }
    }
    private bool _isRaportyOperatyWindowMaximized;
    public bool IsRaportyOperatyWindowMaximized
    {
        get => _isRaportyOperatyWindowMaximized;
        set
        {
            if (!SetProperty(ref _isRaportyOperatyWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsRaportyOperatyResizeGripVisible));
        }
    }
    public bool IsRaportyOperatyResizeGripVisible => !IsRaportyOperatyWindowMaximized;
    public string RaportyOperatyWindowTitle => LocalizationService.Translate("Raporty i operaty");

    public void OpenRaportyOperatyWindow()
    {
        IsRaportyOperatyWindowMinimized = false;
        IsRaportyOperatyWindowMaximized = false;
        IsRaportyOperatyWindowOpen = true;
        OnRaportyOperatyOpened();
    }
    public void CloseRaportyOperatyWindow()
    {
        IsRaportyOperatyWindowOpen = false;
        IsRaportyOperatyWindowMinimized = false;
        IsRaportyOperatyWindowMaximized = false;
    }
    public void MinimizeRaportyOperatyWindow()
    {
        if (!IsRaportyOperatyWindowOpen) return;
        IsRaportyOperatyWindowMinimized = true;
        IsRaportyOperatyWindowMaximized = false;
    }
    public void RestoreRaportyOperatyWindow()
    {
        if (!IsRaportyOperatyWindowOpen) return;
        IsRaportyOperatyWindowMinimized = false;
    }

    // ========== Eksport / import formatów ==========
    private bool _isFormatyWymienneWindowOpen;
    public bool IsFormatyWymienneWindowOpen
    {
        get => _isFormatyWymienneWindowOpen;
        private set
        {
            if (!SetProperty(ref _isFormatyWymienneWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsFormatyWymienneWindowVisible));
            OnPropertyChanged(nameof(IsFormatyWymienneTaskbarVisible));
        }
    }
    public bool IsFormatyWymienneWindowVisible => IsFormatyWymienneWindowOpen && !IsFormatyWymienneWindowMinimized;
    public bool IsFormatyWymienneTaskbarVisible => IsFormatyWymienneWindowOpen && IsFormatyWymienneWindowMinimized;
    private bool _isFormatyWymienneWindowMinimized;
    public bool IsFormatyWymienneWindowMinimized
    {
        get => _isFormatyWymienneWindowMinimized;
        set
        {
            if (!SetProperty(ref _isFormatyWymienneWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsFormatyWymienneWindowVisible));
            OnPropertyChanged(nameof(IsFormatyWymienneTaskbarVisible));
        }
    }
    private bool _isFormatyWymienneWindowMaximized;
    public bool IsFormatyWymienneWindowMaximized
    {
        get => _isFormatyWymienneWindowMaximized;
        set
        {
            if (!SetProperty(ref _isFormatyWymienneWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsFormatyWymienneResizeGripVisible));
        }
    }
    public bool IsFormatyWymienneResizeGripVisible => !IsFormatyWymienneWindowMaximized;
    public string FormatyWymienneWindowTitle => LocalizationService.Translate("Eksport / import formatów");

    public void OpenFormatyWymienneWindow()
    {
        IsFormatyWymienneWindowMinimized = false;
        IsFormatyWymienneWindowMaximized = false;
        IsFormatyWymienneWindowOpen = true;
        OnFormatyWymienneOpened();
    }
    public void CloseFormatyWymienneWindow()
    {
        IsFormatyWymienneWindowOpen = false;
        IsFormatyWymienneWindowMinimized = false;
        IsFormatyWymienneWindowMaximized = false;
    }
    public void MinimizeFormatyWymienneWindow()
    {
        if (!IsFormatyWymienneWindowOpen) return;
        IsFormatyWymienneWindowMinimized = true;
        IsFormatyWymienneWindowMaximized = false;
    }
    public void RestoreFormatyWymienneWindow()
    {
        if (!IsFormatyWymienneWindowOpen) return;
        IsFormatyWymienneWindowMinimized = false;
    }

    // ========== Transformacje układów ==========
    private bool _isTransformacjeCrsWindowOpen;
    public bool IsTransformacjeCrsWindowOpen
    {
        get => _isTransformacjeCrsWindowOpen;
        private set
        {
            if (!SetProperty(ref _isTransformacjeCrsWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsTransformacjeCrsWindowVisible));
            OnPropertyChanged(nameof(IsTransformacjeCrsTaskbarVisible));
        }
    }
    public bool IsTransformacjeCrsWindowVisible => IsTransformacjeCrsWindowOpen && !IsTransformacjeCrsWindowMinimized;
    public bool IsTransformacjeCrsTaskbarVisible => IsTransformacjeCrsWindowOpen && IsTransformacjeCrsWindowMinimized;
    private bool _isTransformacjeCrsWindowMinimized;
    public bool IsTransformacjeCrsWindowMinimized
    {
        get => _isTransformacjeCrsWindowMinimized;
        set
        {
            if (!SetProperty(ref _isTransformacjeCrsWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsTransformacjeCrsWindowVisible));
            OnPropertyChanged(nameof(IsTransformacjeCrsTaskbarVisible));
        }
    }
    private bool _isTransformacjeCrsWindowMaximized;
    public bool IsTransformacjeCrsWindowMaximized
    {
        get => _isTransformacjeCrsWindowMaximized;
        set
        {
            if (!SetProperty(ref _isTransformacjeCrsWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsTransformacjeCrsResizeGripVisible));
        }
    }
    public bool IsTransformacjeCrsResizeGripVisible => !IsTransformacjeCrsWindowMaximized;
    public string TransformacjeCrsWindowTitle => LocalizationService.Translate("Transformacje układów");

    public void OpenTransformacjeCrsWindow()
    {
        IsTransformacjeCrsWindowMinimized = false;
        IsTransformacjeCrsWindowMaximized = false;
        IsTransformacjeCrsWindowOpen = true;
        OnTransformacjeCrsOpened();
    }
    public void CloseTransformacjeCrsWindow()
    {
        IsTransformacjeCrsWindowOpen = false;
        IsTransformacjeCrsWindowMinimized = false;
        IsTransformacjeCrsWindowMaximized = false;
    }
    public void MinimizeTransformacjeCrsWindow()
    {
        if (!IsTransformacjeCrsWindowOpen) return;
        IsTransformacjeCrsWindowMinimized = true;
        IsTransformacjeCrsWindowMaximized = false;
    }
    public void RestoreTransformacjeCrsWindow()
    {
        if (!IsTransformacjeCrsWindowOpen) return;
        IsTransformacjeCrsWindowMinimized = false;
    }

    // ========== Działki / powierzchnie ==========
    private bool _isDzialkiWindowOpen;
    public bool IsDzialkiWindowOpen
    {
        get => _isDzialkiWindowOpen;
        private set
        {
            if (!SetProperty(ref _isDzialkiWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsDzialkiWindowVisible));
            OnPropertyChanged(nameof(IsDzialkiTaskbarVisible));
        }
    }
    public bool IsDzialkiWindowVisible => IsDzialkiWindowOpen && !IsDzialkiWindowMinimized;
    public bool IsDzialkiTaskbarVisible => IsDzialkiWindowOpen && IsDzialkiWindowMinimized;
    private bool _isDzialkiWindowMinimized;
    public bool IsDzialkiWindowMinimized
    {
        get => _isDzialkiWindowMinimized;
        set
        {
            if (!SetProperty(ref _isDzialkiWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsDzialkiWindowVisible));
            OnPropertyChanged(nameof(IsDzialkiTaskbarVisible));
        }
    }
    private bool _isDzialkiWindowMaximized;
    public bool IsDzialkiWindowMaximized
    {
        get => _isDzialkiWindowMaximized;
        set
        {
            if (!SetProperty(ref _isDzialkiWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsDzialkiResizeGripVisible));
        }
    }
    public bool IsDzialkiResizeGripVisible => !IsDzialkiWindowMaximized;
    public string DzialkiWindowTitle => LocalizationService.Translate("Działki / powierzchnie");

    public void OpenDzialkiWindow()
    {
        IsDzialkiWindowMinimized = false;
        IsDzialkiWindowMaximized = false;
        IsDzialkiWindowOpen = true;
        OnDzialkiOpened();
    }
    public void CloseDzialkiWindow()
    {
        IsDzialkiWindowOpen = false;
        IsDzialkiWindowMinimized = false;
        IsDzialkiWindowMaximized = false;
    }
    public void MinimizeDzialkiWindow()
    {
        if (!IsDzialkiWindowOpen) return;
        IsDzialkiWindowMinimized = true;
        IsDzialkiWindowMaximized = false;
    }
    public void RestoreDzialkiWindow()
    {
        if (!IsDzialkiWindowOpen) return;
        IsDzialkiWindowMinimized = false;
    }

    // ========== Sieć niwelacyjna ==========
    private bool _isSiecNiwelacyjnaWindowOpen;
    public bool IsSiecNiwelacyjnaWindowOpen
    {
        get => _isSiecNiwelacyjnaWindowOpen;
        private set
        {
            if (!SetProperty(ref _isSiecNiwelacyjnaWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsSiecNiwelacyjnaWindowVisible));
            OnPropertyChanged(nameof(IsSiecNiwelacyjnaTaskbarVisible));
        }
    }
    public bool IsSiecNiwelacyjnaWindowVisible => IsSiecNiwelacyjnaWindowOpen && !IsSiecNiwelacyjnaWindowMinimized;
    public bool IsSiecNiwelacyjnaTaskbarVisible => IsSiecNiwelacyjnaWindowOpen && IsSiecNiwelacyjnaWindowMinimized;
    private bool _isSiecNiwelacyjnaWindowMinimized;
    public bool IsSiecNiwelacyjnaWindowMinimized
    {
        get => _isSiecNiwelacyjnaWindowMinimized;
        set
        {
            if (!SetProperty(ref _isSiecNiwelacyjnaWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsSiecNiwelacyjnaWindowVisible));
            OnPropertyChanged(nameof(IsSiecNiwelacyjnaTaskbarVisible));
        }
    }
    private bool _isSiecNiwelacyjnaWindowMaximized;
    public bool IsSiecNiwelacyjnaWindowMaximized
    {
        get => _isSiecNiwelacyjnaWindowMaximized;
        set
        {
            if (!SetProperty(ref _isSiecNiwelacyjnaWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsSiecNiwelacyjnaResizeGripVisible));
        }
    }
    public bool IsSiecNiwelacyjnaResizeGripVisible => !IsSiecNiwelacyjnaWindowMaximized;
    public string SiecNiwelacyjnaWindowTitle =>
        LocalizationService.Translate("Sieć niwelacyjna — MNW + diagnostyka błędów");

    public void OpenSiecNiwelacyjnaWindow()
    {
        IsSiecNiwelacyjnaWindowMinimized = false;
        IsSiecNiwelacyjnaWindowMaximized = false;
        IsSiecNiwelacyjnaWindowOpen = true;
        OnSiecNiwelacyjnaOpened();
    }
    public void CloseSiecNiwelacyjnaWindow()
    {
        IsSiecNiwelacyjnaWindowOpen = false;
        IsSiecNiwelacyjnaWindowMinimized = false;
        IsSiecNiwelacyjnaWindowMaximized = false;
    }
    public void MinimizeSiecNiwelacyjnaWindow()
    {
        if (!IsSiecNiwelacyjnaWindowOpen) return;
        IsSiecNiwelacyjnaWindowMinimized = true;
        IsSiecNiwelacyjnaWindowMaximized = false;
    }
    public void RestoreSiecNiwelacyjnaWindow()
    {
        if (!IsSiecNiwelacyjnaWindowOpen) return;
        IsSiecNiwelacyjnaWindowMinimized = false;
    }

    // ========== Kalkulator geodezyjny ==========
    private bool _isKalkulatorGeoWindowOpen;
    public bool IsKalkulatorGeoWindowOpen
    {
        get => _isKalkulatorGeoWindowOpen;
        private set
        {
            if (!SetProperty(ref _isKalkulatorGeoWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsKalkulatorGeoWindowVisible));
            OnPropertyChanged(nameof(IsKalkulatorGeoTaskbarVisible));
        }
    }
    public bool IsKalkulatorGeoWindowVisible => IsKalkulatorGeoWindowOpen && !IsKalkulatorGeoWindowMinimized;
    public bool IsKalkulatorGeoTaskbarVisible => IsKalkulatorGeoWindowOpen && IsKalkulatorGeoWindowMinimized;
    private bool _isKalkulatorGeoWindowMinimized;
    public bool IsKalkulatorGeoWindowMinimized
    {
        get => _isKalkulatorGeoWindowMinimized;
        set
        {
            if (!SetProperty(ref _isKalkulatorGeoWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsKalkulatorGeoWindowVisible));
            OnPropertyChanged(nameof(IsKalkulatorGeoTaskbarVisible));
        }
    }
    private bool _isKalkulatorGeoWindowMaximized;
    public bool IsKalkulatorGeoWindowMaximized
    {
        get => _isKalkulatorGeoWindowMaximized;
        set
        {
            if (!SetProperty(ref _isKalkulatorGeoWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsKalkulatorGeoResizeGripVisible));
        }
    }
    public bool IsKalkulatorGeoResizeGripVisible => !IsKalkulatorGeoWindowMaximized;
    public string KalkulatorGeoWindowTitle => LocalizationService.Translate("Kalkulator geodezyjny");

    public void OpenKalkulatorGeoWindow()
    {
        IsKalkulatorGeoWindowMinimized = false;
        IsKalkulatorGeoWindowMaximized = false;
        IsKalkulatorGeoWindowOpen = true;
        OnKalkulatorGeoOpened();
    }
    public void CloseKalkulatorGeoWindow()
    {
        IsKalkulatorGeoWindowOpen = false;
        IsKalkulatorGeoWindowMinimized = false;
        IsKalkulatorGeoWindowMaximized = false;
    }
    public void MinimizeKalkulatorGeoWindow()
    {
        if (!IsKalkulatorGeoWindowOpen) return;
        IsKalkulatorGeoWindowMinimized = true;
        IsKalkulatorGeoWindowMaximized = false;
    }
    public void RestoreKalkulatorGeoWindow()
    {
        if (!IsKalkulatorGeoWindowOpen) return;
        IsKalkulatorGeoWindowMinimized = false;
    }

    public void RefreshNewModulesLocalization()
    {
        OnPropertyChanged(nameof(TrasowanieWindowTitle));
        OnPropertyChanged(nameof(PorownanieZbiorowWindowTitle));
        OnPropertyChanged(nameof(RaportyOperatyWindowTitle));
        OnPropertyChanged(nameof(FormatyWymienneWindowTitle));
        OnPropertyChanged(nameof(TransformacjeCrsWindowTitle));
        OnPropertyChanged(nameof(DzialkiWindowTitle));
        OnPropertyChanged(nameof(SiecNiwelacyjnaWindowTitle));
        OnPropertyChanged(nameof(KalkulatorGeoWindowTitle));
        OnPropertyChanged(nameof(MetodyNiwelacjiWindowTitle));
        OnPropertyChanged(nameof(TrasowanieModeOptions));
        OnPropertyChanged(nameof(SelectedTrasowanieMode));
        OnPropertyChanged(nameof(PorownanieMatchOptions));
        OnPropertyChanged(nameof(SelectedPorownanieMatch));
        OnPropertyChanged(nameof(RaportyOperatyModeOptions));
        OnPropertyChanged(nameof(SelectedRaportyOperatyMode));
        OnPropertyChanged(nameof(RaportyExportFormatOptions));
        OnPropertyChanged(nameof(SelectedRaportyExportFormat));
        OnPropertyChanged(nameof(FormatyWymienneModeOptions));
        OnPropertyChanged(nameof(SelectedFormatyWymienneMode));
        OnPropertyChanged(nameof(KalkulatorGeoModeOptions));
        OnPropertyChanged(nameof(SelectedKalkulatorGeoMode));
        OnPropertyChanged(nameof(NivGeomModeOptions));
        OnPropertyChanged(nameof(SelectedNivGeomMode));
        OnPropertyChanged(nameof(MetodyNiwModeOptions));
        OnPropertyChanged(nameof(SelectedMetodyNiwMode));
    }
}
