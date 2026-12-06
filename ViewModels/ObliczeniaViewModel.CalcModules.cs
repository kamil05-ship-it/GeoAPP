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
    // ========== Domiar liniowy / ortogonalny ==========
    private bool _isDomiarWindowOpen;
    public bool IsDomiarWindowOpen
    {
        get => _isDomiarWindowOpen;
        private set
        {
            if (!SetProperty(ref _isDomiarWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsDomiarWindowVisible));
            OnPropertyChanged(nameof(IsDomiarTaskbarVisible));
        }
    }
    public bool IsDomiarWindowVisible => IsDomiarWindowOpen && !IsDomiarWindowMinimized;
    public bool IsDomiarTaskbarVisible => IsDomiarWindowOpen && IsDomiarWindowMinimized;
    private bool _isDomiarWindowMinimized;
    public bool IsDomiarWindowMinimized
    {
        get => _isDomiarWindowMinimized;
        set
        {
            if (!SetProperty(ref _isDomiarWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsDomiarWindowVisible));
            OnPropertyChanged(nameof(IsDomiarTaskbarVisible));
        }
    }
    private bool _isDomiarWindowMaximized;
    public bool IsDomiarWindowMaximized
    {
        get => _isDomiarWindowMaximized;
        set
        {
            if (!SetProperty(ref _isDomiarWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsDomiarResizeGripVisible));
        }
    }
    public bool IsDomiarResizeGripVisible => !IsDomiarWindowMaximized;
    public string DomiarWindowTitle => LocalizationService.Translate("Domiar (ortogonalny / biegunowy)");

    public void OpenDomiarWindow()
    {
        IsDomiarWindowMinimized = false;
        IsDomiarWindowMaximized = false;
        IsDomiarWindowOpen = true;
        OnDomiarOpened();
    }
    public void CloseDomiarWindow()
    {
        IsDomiarWindowOpen = false;
        IsDomiarWindowMinimized = false;
        IsDomiarWindowMaximized = false;
    }
    public void MinimizeDomiarWindow()
    {
        if (!IsDomiarWindowOpen) return;
        IsDomiarWindowMinimized = true;
        IsDomiarWindowMaximized = false;
    }
    public void RestoreDomiarWindow()
    {
        if (!IsDomiarWindowOpen) return;
        IsDomiarWindowMinimized = false;
    }

    // ========== Wcięcie wstecz ==========
    private bool _isWciecieWsteczWindowOpen;
    public bool IsWciecieWsteczWindowOpen
    {
        get => _isWciecieWsteczWindowOpen;
        private set
        {
            if (!SetProperty(ref _isWciecieWsteczWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsWciecieWsteczWindowVisible));
            OnPropertyChanged(nameof(IsWciecieWsteczTaskbarVisible));
        }
    }
    public bool IsWciecieWsteczWindowVisible => IsWciecieWsteczWindowOpen && !IsWciecieWsteczWindowMinimized;
    public bool IsWciecieWsteczTaskbarVisible => IsWciecieWsteczWindowOpen && IsWciecieWsteczWindowMinimized;
    private bool _isWciecieWsteczWindowMinimized;
    public bool IsWciecieWsteczWindowMinimized
    {
        get => _isWciecieWsteczWindowMinimized;
        set
        {
            if (!SetProperty(ref _isWciecieWsteczWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsWciecieWsteczWindowVisible));
            OnPropertyChanged(nameof(IsWciecieWsteczTaskbarVisible));
        }
    }
    private bool _isWciecieWsteczWindowMaximized;
    public bool IsWciecieWsteczWindowMaximized
    {
        get => _isWciecieWsteczWindowMaximized;
        set
        {
            if (!SetProperty(ref _isWciecieWsteczWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsWciecieWsteczResizeGripVisible));
        }
    }
    public bool IsWciecieWsteczResizeGripVisible => !IsWciecieWsteczWindowMaximized;
    public string WciecieWsteczWindowTitle => LocalizationService.Translate("Wcięcie wstecz");

    public void OpenWciecieWsteczWindow()
    {
        IsWciecieWsteczWindowMinimized = false;
        IsWciecieWsteczWindowMaximized = false;
        IsWciecieWsteczWindowOpen = true;
        OnWciecieWsteczOpened();
    }
    public void CloseWciecieWsteczWindow()
    {
        IsWciecieWsteczWindowOpen = false;
        IsWciecieWsteczWindowMinimized = false;
        IsWciecieWsteczWindowMaximized = false;
    }
    public void MinimizeWciecieWsteczWindow()
    {
        if (!IsWciecieWsteczWindowOpen) return;
        IsWciecieWsteczWindowMinimized = true;
        IsWciecieWsteczWindowMaximized = false;
    }
    public void RestoreWciecieWsteczWindow()
    {
        if (!IsWciecieWsteczWindowOpen) return;
        IsWciecieWsteczWindowMinimized = false;
    }

    // ========== Przecięcie prostych / łuków ==========
    private bool _isPrzeciecieWindowOpen;
    public bool IsPrzeciecieWindowOpen
    {
        get => _isPrzeciecieWindowOpen;
        private set
        {
            if (!SetProperty(ref _isPrzeciecieWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsPrzeciecieWindowVisible));
            OnPropertyChanged(nameof(IsPrzeciecieTaskbarVisible));
        }
    }
    public bool IsPrzeciecieWindowVisible => IsPrzeciecieWindowOpen && !IsPrzeciecieWindowMinimized;
    public bool IsPrzeciecieTaskbarVisible => IsPrzeciecieWindowOpen && IsPrzeciecieWindowMinimized;
    private bool _isPrzeciecieWindowMinimized;
    public bool IsPrzeciecieWindowMinimized
    {
        get => _isPrzeciecieWindowMinimized;
        set
        {
            if (!SetProperty(ref _isPrzeciecieWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsPrzeciecieWindowVisible));
            OnPropertyChanged(nameof(IsPrzeciecieTaskbarVisible));
        }
    }
    private bool _isPrzeciecieWindowMaximized;
    public bool IsPrzeciecieWindowMaximized
    {
        get => _isPrzeciecieWindowMaximized;
        set
        {
            if (!SetProperty(ref _isPrzeciecieWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsPrzeciecieResizeGripVisible));
        }
    }
    public bool IsPrzeciecieResizeGripVisible => !IsPrzeciecieWindowMaximized;
    public string PrzeciecieWindowTitle => LocalizationService.Translate("Przecięcie prostych / łuków");

    public void OpenPrzeciecieWindow()
    {
        IsPrzeciecieWindowMinimized = false;
        IsPrzeciecieWindowMaximized = false;
        IsPrzeciecieWindowOpen = true;
        OnPrzeciecieOpened();
    }
    public void ClosePrzeciecieWindow()
    {
        IsPrzeciecieWindowOpen = false;
        IsPrzeciecieWindowMinimized = false;
        IsPrzeciecieWindowMaximized = false;
    }
    public void MinimizePrzeciecieWindow()
    {
        if (!IsPrzeciecieWindowOpen) return;
        IsPrzeciecieWindowMinimized = true;
        IsPrzeciecieWindowMaximized = false;
    }
    public void RestorePrzeciecieWindow()
    {
        if (!IsPrzeciecieWindowOpen) return;
        IsPrzeciecieWindowMinimized = false;
    }

    // ========== Transformacja Helmerta / afiniczna ==========
    private bool _isHelmertWindowOpen;
    public bool IsHelmertWindowOpen
    {
        get => _isHelmertWindowOpen;
        private set
        {
            if (!SetProperty(ref _isHelmertWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsHelmertWindowVisible));
            OnPropertyChanged(nameof(IsHelmertTaskbarVisible));
        }
    }
    public bool IsHelmertWindowVisible => IsHelmertWindowOpen && !IsHelmertWindowMinimized;
    public bool IsHelmertTaskbarVisible => IsHelmertWindowOpen && IsHelmertWindowMinimized;
    private bool _isHelmertWindowMinimized;
    public bool IsHelmertWindowMinimized
    {
        get => _isHelmertWindowMinimized;
        set
        {
            if (!SetProperty(ref _isHelmertWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsHelmertWindowVisible));
            OnPropertyChanged(nameof(IsHelmertTaskbarVisible));
        }
    }
    private bool _isHelmertWindowMaximized;
    public bool IsHelmertWindowMaximized
    {
        get => _isHelmertWindowMaximized;
        set
        {
            if (!SetProperty(ref _isHelmertWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsHelmertResizeGripVisible));
        }
    }
    public bool IsHelmertResizeGripVisible => !IsHelmertWindowMaximized;
    public string HelmertWindowTitle => LocalizationService.Translate("Transformacja Helmerta / afiniczna");

    public void OpenHelmertWindow()
    {
        IsHelmertWindowMinimized = false;
        IsHelmertWindowMaximized = false;
        IsHelmertWindowOpen = true;
        OnHelmertOpened();
    }
    public void CloseHelmertWindow()
    {
        IsHelmertWindowOpen = false;
        IsHelmertWindowMinimized = false;
        IsHelmertWindowMaximized = false;
    }
    public void MinimizeHelmertWindow()
    {
        if (!IsHelmertWindowOpen) return;
        IsHelmertWindowMinimized = true;
        IsHelmertWindowMaximized = false;
    }
    public void RestoreHelmertWindow()
    {
        if (!IsHelmertWindowOpen) return;
        IsHelmertWindowMinimized = false;
    }

    // ========== Objętości / powierzchnie ==========
    private bool _isObjetosciWindowOpen;
    public bool IsObjetosciWindowOpen
    {
        get => _isObjetosciWindowOpen;
        private set
        {
            if (!SetProperty(ref _isObjetosciWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsObjetosciWindowVisible));
            OnPropertyChanged(nameof(IsObjetosciTaskbarVisible));
        }
    }
    public bool IsObjetosciWindowVisible => IsObjetosciWindowOpen && !IsObjetosciWindowMinimized;
    public bool IsObjetosciTaskbarVisible => IsObjetosciWindowOpen && IsObjetosciWindowMinimized;
    private bool _isObjetosciWindowMinimized;
    public bool IsObjetosciWindowMinimized
    {
        get => _isObjetosciWindowMinimized;
        set
        {
            if (!SetProperty(ref _isObjetosciWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsObjetosciWindowVisible));
            OnPropertyChanged(nameof(IsObjetosciTaskbarVisible));
        }
    }
    private bool _isObjetosciWindowMaximized;
    public bool IsObjetosciWindowMaximized
    {
        get => _isObjetosciWindowMaximized;
        set
        {
            if (!SetProperty(ref _isObjetosciWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsObjetosciResizeGripVisible));
        }
    }
    public bool IsObjetosciResizeGripVisible => !IsObjetosciWindowMaximized;
    public string ObjetosciWindowTitle => LocalizationService.Translate("Objętości / powierzchnie");

    public void OpenObjetosciWindow()
    {
        IsObjetosciWindowMinimized = false;
        IsObjetosciWindowMaximized = false;
        IsObjetosciWindowOpen = true;
        OnObjetosciOpened();
    }
    public void CloseObjetosciWindow()
    {
        IsObjetosciWindowOpen = false;
        IsObjetosciWindowMinimized = false;
        IsObjetosciWindowMaximized = false;
    }
    public void MinimizeObjetosciWindow()
    {
        if (!IsObjetosciWindowOpen) return;
        IsObjetosciWindowMinimized = true;
        IsObjetosciWindowMaximized = false;
    }
    public void RestoreObjetosciWindow()
    {
        if (!IsObjetosciWindowOpen) return;
        IsObjetosciWindowMinimized = false;
    }

    // ========== Niwelacja geometryczna ==========
    private bool _isNiwelacjaWindowOpen;
    public bool IsNiwelacjaWindowOpen
    {
        get => _isNiwelacjaWindowOpen;
        private set
        {
            if (!SetProperty(ref _isNiwelacjaWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsNiwelacjaWindowVisible));
            OnPropertyChanged(nameof(IsNiwelacjaTaskbarVisible));
        }
    }
    public bool IsNiwelacjaWindowVisible => IsNiwelacjaWindowOpen && !IsNiwelacjaWindowMinimized;
    public bool IsNiwelacjaTaskbarVisible => IsNiwelacjaWindowOpen && IsNiwelacjaWindowMinimized;
    private bool _isNiwelacjaWindowMinimized;
    public bool IsNiwelacjaWindowMinimized
    {
        get => _isNiwelacjaWindowMinimized;
        set
        {
            if (!SetProperty(ref _isNiwelacjaWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsNiwelacjaWindowVisible));
            OnPropertyChanged(nameof(IsNiwelacjaTaskbarVisible));
        }
    }
    private bool _isNiwelacjaWindowMaximized;
    public bool IsNiwelacjaWindowMaximized
    {
        get => _isNiwelacjaWindowMaximized;
        set
        {
            if (!SetProperty(ref _isNiwelacjaWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsNiwelacjaResizeGripVisible));
        }
    }
    public bool IsNiwelacjaResizeGripVisible => !IsNiwelacjaWindowMaximized;
    public string NiwelacjaWindowTitle => LocalizationService.Translate("Niwelacja geometryczna — warianty + diagnostyka");

    public void OpenNiwelacjaWindow()
    {
        IsNiwelacjaWindowMinimized = false;
        IsNiwelacjaWindowMaximized = false;
        IsNiwelacjaWindowOpen = true;
        OnNiwelacjaOpened();
    }
    public void CloseNiwelacjaWindow()
    {
        IsNiwelacjaWindowOpen = false;
        IsNiwelacjaWindowMinimized = false;
        IsNiwelacjaWindowMaximized = false;
    }
    public void MinimizeNiwelacjaWindow()
    {
        if (!IsNiwelacjaWindowOpen) return;
        IsNiwelacjaWindowMinimized = true;
        IsNiwelacjaWindowMaximized = false;
    }
    public void RestoreNiwelacjaWindow()
    {
        if (!IsNiwelacjaWindowOpen) return;
        IsNiwelacjaWindowMinimized = false;
    }

    // ========== Tachymetria z redukcjami ==========
    private bool _isTachymetriaWindowOpen;
    public bool IsTachymetriaWindowOpen
    {
        get => _isTachymetriaWindowOpen;
        private set
        {
            if (!SetProperty(ref _isTachymetriaWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsTachymetriaWindowVisible));
            OnPropertyChanged(nameof(IsTachymetriaTaskbarVisible));
        }
    }
    public bool IsTachymetriaWindowVisible => IsTachymetriaWindowOpen && !IsTachymetriaWindowMinimized;
    public bool IsTachymetriaTaskbarVisible => IsTachymetriaWindowOpen && IsTachymetriaWindowMinimized;
    private bool _isTachymetriaWindowMinimized;
    public bool IsTachymetriaWindowMinimized
    {
        get => _isTachymetriaWindowMinimized;
        set
        {
            if (!SetProperty(ref _isTachymetriaWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsTachymetriaWindowVisible));
            OnPropertyChanged(nameof(IsTachymetriaTaskbarVisible));
        }
    }
    private bool _isTachymetriaWindowMaximized;
    public bool IsTachymetriaWindowMaximized
    {
        get => _isTachymetriaWindowMaximized;
        set
        {
            if (!SetProperty(ref _isTachymetriaWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsTachymetriaResizeGripVisible));
        }
    }
    public bool IsTachymetriaResizeGripVisible => !IsTachymetriaWindowMaximized;
    public string TachymetriaWindowTitle => LocalizationService.Translate("Tachymetria z redukcjami");

    public void OpenTachymetriaWindow()
    {
        IsTachymetriaWindowMinimized = false;
        IsTachymetriaWindowMaximized = false;
        IsTachymetriaWindowOpen = true;
        OnTachymetriaOpened();
    }
    public void CloseTachymetriaWindow()
    {
        IsTachymetriaWindowOpen = false;
        IsTachymetriaWindowMinimized = false;
        IsTachymetriaWindowMaximized = false;
    }
    public void MinimizeTachymetriaWindow()
    {
        if (!IsTachymetriaWindowOpen) return;
        IsTachymetriaWindowMinimized = true;
        IsTachymetriaWindowMaximized = false;
    }
    public void RestoreTachymetriaWindow()
    {
        if (!IsTachymetriaWindowOpen) return;
        IsTachymetriaWindowMinimized = false;
    }

    // ========== Domiar / wcięcie wysokościowe ==========
    private bool _isDomiarHWindowOpen;
    public bool IsDomiarHWindowOpen
    {
        get => _isDomiarHWindowOpen;
        private set
        {
            if (!SetProperty(ref _isDomiarHWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsDomiarHWindowVisible));
            OnPropertyChanged(nameof(IsDomiarHTaskbarVisible));
        }
    }
    public bool IsDomiarHWindowVisible => IsDomiarHWindowOpen && !IsDomiarHWindowMinimized;
    public bool IsDomiarHTaskbarVisible => IsDomiarHWindowOpen && IsDomiarHWindowMinimized;
    private bool _isDomiarHWindowMinimized;
    public bool IsDomiarHWindowMinimized
    {
        get => _isDomiarHWindowMinimized;
        set
        {
            if (!SetProperty(ref _isDomiarHWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsDomiarHWindowVisible));
            OnPropertyChanged(nameof(IsDomiarHTaskbarVisible));
        }
    }
    private bool _isDomiarHWindowMaximized;
    public bool IsDomiarHWindowMaximized
    {
        get => _isDomiarHWindowMaximized;
        set
        {
            if (!SetProperty(ref _isDomiarHWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsDomiarHResizeGripVisible));
        }
    }
    public bool IsDomiarHResizeGripVisible => !IsDomiarHWindowMaximized;
    public string DomiarHWindowTitle => LocalizationService.Translate("Domiar / wcięcie wysokościowe");

    public void OpenDomiarHWindow()
    {
        IsDomiarHWindowMinimized = false;
        IsDomiarHWindowMaximized = false;
        IsDomiarHWindowOpen = true;
        OnDomiarHOpened();
    }
    public void CloseDomiarHWindow()
    {
        IsDomiarHWindowOpen = false;
        IsDomiarHWindowMinimized = false;
        IsDomiarHWindowMaximized = false;
    }
    public void MinimizeDomiarHWindow()
    {
        if (!IsDomiarHWindowOpen) return;
        IsDomiarHWindowMinimized = true;
        IsDomiarHWindowMaximized = false;
    }
    public void RestoreDomiarHWindow()
    {
        if (!IsDomiarHWindowOpen) return;
        IsDomiarHWindowMinimized = false;
    }

    // ========== Kalibracja lokalna GNSS ↔ osnowa ==========
    private bool _isKalibracjaGnssWindowOpen;
    public bool IsKalibracjaGnssWindowOpen
    {
        get => _isKalibracjaGnssWindowOpen;
        private set
        {
            if (!SetProperty(ref _isKalibracjaGnssWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsKalibracjaGnssWindowVisible));
            OnPropertyChanged(nameof(IsKalibracjaGnssTaskbarVisible));
        }
    }
    public bool IsKalibracjaGnssWindowVisible => IsKalibracjaGnssWindowOpen && !IsKalibracjaGnssWindowMinimized;
    public bool IsKalibracjaGnssTaskbarVisible => IsKalibracjaGnssWindowOpen && IsKalibracjaGnssWindowMinimized;
    private bool _isKalibracjaGnssWindowMinimized;
    public bool IsKalibracjaGnssWindowMinimized
    {
        get => _isKalibracjaGnssWindowMinimized;
        set
        {
            if (!SetProperty(ref _isKalibracjaGnssWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsKalibracjaGnssWindowVisible));
            OnPropertyChanged(nameof(IsKalibracjaGnssTaskbarVisible));
        }
    }
    private bool _isKalibracjaGnssWindowMaximized;
    public bool IsKalibracjaGnssWindowMaximized
    {
        get => _isKalibracjaGnssWindowMaximized;
        set
        {
            if (!SetProperty(ref _isKalibracjaGnssWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsKalibracjaGnssResizeGripVisible));
        }
    }
    public bool IsKalibracjaGnssResizeGripVisible => !IsKalibracjaGnssWindowMaximized;
    public string KalibracjaGnssWindowTitle => LocalizationService.Translate("Kalibracja lokalna GNSS ↔ osnowa");

    public void OpenKalibracjaGnssWindow()
    {
        IsKalibracjaGnssWindowMinimized = false;
        IsKalibracjaGnssWindowMaximized = false;
        IsKalibracjaGnssWindowOpen = true;
        OnKalibracjaGnssOpened();
    }
    public void CloseKalibracjaGnssWindow()
    {
        IsKalibracjaGnssWindowOpen = false;
        IsKalibracjaGnssWindowMinimized = false;
        IsKalibracjaGnssWindowMaximized = false;
    }
    public void MinimizeKalibracjaGnssWindow()
    {
        if (!IsKalibracjaGnssWindowOpen) return;
        IsKalibracjaGnssWindowMinimized = true;
        IsKalibracjaGnssWindowMaximized = false;
    }
    public void RestoreKalibracjaGnssWindow()
    {
        if (!IsKalibracjaGnssWindowOpen) return;
        IsKalibracjaGnssWindowMinimized = false;
    }

    // ========== Raporty klasyczne ==========
    private bool _isRaportyWindowOpen;
    public bool IsRaportyWindowOpen
    {
        get => _isRaportyWindowOpen;
        private set
        {
            if (!SetProperty(ref _isRaportyWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsRaportyWindowVisible));
            OnPropertyChanged(nameof(IsRaportyTaskbarVisible));
        }
    }
    public bool IsRaportyWindowVisible => IsRaportyWindowOpen && !IsRaportyWindowMinimized;
    public bool IsRaportyTaskbarVisible => IsRaportyWindowOpen && IsRaportyWindowMinimized;
    private bool _isRaportyWindowMinimized;
    public bool IsRaportyWindowMinimized
    {
        get => _isRaportyWindowMinimized;
        set
        {
            if (!SetProperty(ref _isRaportyWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsRaportyWindowVisible));
            OnPropertyChanged(nameof(IsRaportyTaskbarVisible));
        }
    }
    private bool _isRaportyWindowMaximized;
    public bool IsRaportyWindowMaximized
    {
        get => _isRaportyWindowMaximized;
        set
        {
            if (!SetProperty(ref _isRaportyWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsRaportyResizeGripVisible));
        }
    }
    public bool IsRaportyResizeGripVisible => !IsRaportyWindowMaximized;
    public string RaportyWindowTitle => LocalizationService.Translate("Raporty klasyczne");

    public void OpenRaportyWindow()
    {
        IsRaportyWindowMinimized = false;
        IsRaportyWindowMaximized = false;
        IsRaportyWindowOpen = true;
        OnRaportyOpened();
    }
    public void CloseRaportyWindow()
    {
        IsRaportyWindowOpen = false;
        IsRaportyWindowMinimized = false;
        IsRaportyWindowMaximized = false;
    }
    public void MinimizeRaportyWindow()
    {
        if (!IsRaportyWindowOpen) return;
        IsRaportyWindowMinimized = true;
        IsRaportyWindowMaximized = false;
    }
    public void RestoreRaportyWindow()
    {
        if (!IsRaportyWindowOpen) return;
        IsRaportyWindowMinimized = false;
    }

    // ========== Analiza dokładnościowa ==========
    private bool _isAnalizaDokladnosciowaWindowOpen;
    public bool IsAnalizaDokladnosciowaWindowOpen
    {
        get => _isAnalizaDokladnosciowaWindowOpen;
        private set
        {
            if (!SetProperty(ref _isAnalizaDokladnosciowaWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsAnalizaDokladnosciowaWindowVisible));
            OnPropertyChanged(nameof(IsAnalizaDokladnosciowaTaskbarVisible));
        }
    }
    public bool IsAnalizaDokladnosciowaWindowVisible =>
        IsAnalizaDokladnosciowaWindowOpen && !IsAnalizaDokladnosciowaWindowMinimized;
    public bool IsAnalizaDokladnosciowaTaskbarVisible =>
        IsAnalizaDokladnosciowaWindowOpen && IsAnalizaDokladnosciowaWindowMinimized;
    private bool _isAnalizaDokladnosciowaWindowMinimized;
    public bool IsAnalizaDokladnosciowaWindowMinimized
    {
        get => _isAnalizaDokladnosciowaWindowMinimized;
        set
        {
            if (!SetProperty(ref _isAnalizaDokladnosciowaWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsAnalizaDokladnosciowaWindowVisible));
            OnPropertyChanged(nameof(IsAnalizaDokladnosciowaTaskbarVisible));
        }
    }
    private bool _isAnalizaDokladnosciowaWindowMaximized;
    public bool IsAnalizaDokladnosciowaWindowMaximized
    {
        get => _isAnalizaDokladnosciowaWindowMaximized;
        set
        {
            if (!SetProperty(ref _isAnalizaDokladnosciowaWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsAnalizaDokladnosciowaResizeGripVisible));
        }
    }
    public bool IsAnalizaDokladnosciowaResizeGripVisible => !IsAnalizaDokladnosciowaWindowMaximized;
    public string AnalizaDokladnosciowaWindowTitle =>
        LocalizationService.Translate("Analiza dokładnościowa");

    public void OpenAnalizaDokladnosciowaWindow()
    {
        IsAnalizaDokladnosciowaWindowMinimized = false;
        IsAnalizaDokladnosciowaWindowMaximized = false;
        IsAnalizaDokladnosciowaWindowOpen = true;
        OnAnalizaDokladnosciowaOpened();
    }
    public void CloseAnalizaDokladnosciowaWindow()
    {
        IsAnalizaDokladnosciowaWindowOpen = false;
        IsAnalizaDokladnosciowaWindowMinimized = false;
        IsAnalizaDokladnosciowaWindowMaximized = false;
    }
    public void MinimizeAnalizaDokladnosciowaWindow()
    {
        if (!IsAnalizaDokladnosciowaWindowOpen) return;
        IsAnalizaDokladnosciowaWindowMinimized = true;
        IsAnalizaDokladnosciowaWindowMaximized = false;
    }
    public void RestoreAnalizaDokladnosciowaWindow()
    {
        if (!IsAnalizaDokladnosciowaWindowOpen) return;
        IsAnalizaDokladnosciowaWindowMinimized = false;
    }

    // ========== Analiza statystyczna ==========
    private bool _isAnalizaStatystycznaWindowOpen;
    public bool IsAnalizaStatystycznaWindowOpen
    {
        get => _isAnalizaStatystycznaWindowOpen;
        private set
        {
            if (!SetProperty(ref _isAnalizaStatystycznaWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsAnalizaStatystycznaWindowVisible));
            OnPropertyChanged(nameof(IsAnalizaStatystycznaTaskbarVisible));
        }
    }
    public bool IsAnalizaStatystycznaWindowVisible =>
        IsAnalizaStatystycznaWindowOpen && !IsAnalizaStatystycznaWindowMinimized;
    public bool IsAnalizaStatystycznaTaskbarVisible =>
        IsAnalizaStatystycznaWindowOpen && IsAnalizaStatystycznaWindowMinimized;
    private bool _isAnalizaStatystycznaWindowMinimized;
    public bool IsAnalizaStatystycznaWindowMinimized
    {
        get => _isAnalizaStatystycznaWindowMinimized;
        set
        {
            if (!SetProperty(ref _isAnalizaStatystycznaWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsAnalizaStatystycznaWindowVisible));
            OnPropertyChanged(nameof(IsAnalizaStatystycznaTaskbarVisible));
        }
    }
    private bool _isAnalizaStatystycznaWindowMaximized;
    public bool IsAnalizaStatystycznaWindowMaximized
    {
        get => _isAnalizaStatystycznaWindowMaximized;
        set
        {
            if (!SetProperty(ref _isAnalizaStatystycznaWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsAnalizaStatystycznaResizeGripVisible));
        }
    }
    public bool IsAnalizaStatystycznaResizeGripVisible => !IsAnalizaStatystycznaWindowMaximized;
    public string AnalizaStatystycznaWindowTitle =>
        LocalizationService.Translate("Analiza statystyczna");

    public void OpenAnalizaStatystycznaWindow()
    {
        IsAnalizaStatystycznaWindowMinimized = false;
        IsAnalizaStatystycznaWindowMaximized = false;
        IsAnalizaStatystycznaWindowOpen = true;
        OnAnalizaStatystycznaOpened();
    }
    public void CloseAnalizaStatystycznaWindow()
    {
        IsAnalizaStatystycznaWindowOpen = false;
        IsAnalizaStatystycznaWindowMinimized = false;
        IsAnalizaStatystycznaWindowMaximized = false;
    }
    public void MinimizeAnalizaStatystycznaWindow()
    {
        if (!IsAnalizaStatystycznaWindowOpen) return;
        IsAnalizaStatystycznaWindowMinimized = true;
        IsAnalizaStatystycznaWindowMaximized = false;
    }
    public void RestoreAnalizaStatystycznaWindow()
    {
        if (!IsAnalizaStatystycznaWindowOpen) return;
        IsAnalizaStatystycznaWindowMinimized = false;
    }

    // ========== Kontrola kątów (osnowa) ==========
    private bool _isKontrolaKatowWindowOpen;
    public bool IsKontrolaKatowWindowOpen
    {
        get => _isKontrolaKatowWindowOpen;
        private set
        {
            if (!SetProperty(ref _isKontrolaKatowWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsKontrolaKatowWindowVisible));
            OnPropertyChanged(nameof(IsKontrolaKatowTaskbarVisible));
        }
    }
    public bool IsKontrolaKatowWindowVisible => IsKontrolaKatowWindowOpen && !IsKontrolaKatowWindowMinimized;
    public bool IsKontrolaKatowTaskbarVisible => IsKontrolaKatowWindowOpen && IsKontrolaKatowWindowMinimized;
    private bool _isKontrolaKatowWindowMinimized;
    public bool IsKontrolaKatowWindowMinimized
    {
        get => _isKontrolaKatowWindowMinimized;
        set
        {
            if (!SetProperty(ref _isKontrolaKatowWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsKontrolaKatowWindowVisible));
            OnPropertyChanged(nameof(IsKontrolaKatowTaskbarVisible));
        }
    }
    private bool _isKontrolaKatowWindowMaximized;
    public bool IsKontrolaKatowWindowMaximized
    {
        get => _isKontrolaKatowWindowMaximized;
        set
        {
            if (!SetProperty(ref _isKontrolaKatowWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsKontrolaKatowResizeGripVisible));
        }
    }
    public bool IsKontrolaKatowResizeGripVisible => !IsKontrolaKatowWindowMaximized;
    public string KontrolaKatowWindowTitle => LocalizationService.Translate("Kontrola kątów (osnowa)");

    public void OpenKontrolaKatowWindow()
    {
        IsKontrolaKatowWindowMinimized = false;
        IsKontrolaKatowWindowMaximized = false;
        IsKontrolaKatowWindowOpen = true;
        OnKontrolaKatowOpened();
    }
    public void CloseKontrolaKatowWindow()
    {
        IsKontrolaKatowWindowOpen = false;
        IsKontrolaKatowWindowMinimized = false;
        IsKontrolaKatowWindowMaximized = false;
    }
    public void MinimizeKontrolaKatowWindow()
    {
        if (!IsKontrolaKatowWindowOpen) return;
        IsKontrolaKatowWindowMinimized = true;
        IsKontrolaKatowWindowMaximized = false;
    }
    public void RestoreKontrolaKatowWindow()
    {
        if (!IsKontrolaKatowWindowOpen) return;
        IsKontrolaKatowWindowMinimized = false;
    }

    // ========== Wolne stanowisko ==========
    private bool _isWolneStanowiskoWindowOpen;
    public bool IsWolneStanowiskoWindowOpen
    {
        get => _isWolneStanowiskoWindowOpen;
        private set
        {
            if (!SetProperty(ref _isWolneStanowiskoWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsWolneStanowiskoWindowVisible));
            OnPropertyChanged(nameof(IsWolneStanowiskoTaskbarVisible));
        }
    }
    public bool IsWolneStanowiskoWindowVisible => IsWolneStanowiskoWindowOpen && !IsWolneStanowiskoWindowMinimized;
    public bool IsWolneStanowiskoTaskbarVisible => IsWolneStanowiskoWindowOpen && IsWolneStanowiskoWindowMinimized;
    private bool _isWolneStanowiskoWindowMinimized;
    public bool IsWolneStanowiskoWindowMinimized
    {
        get => _isWolneStanowiskoWindowMinimized;
        set
        {
            if (!SetProperty(ref _isWolneStanowiskoWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsWolneStanowiskoWindowVisible));
            OnPropertyChanged(nameof(IsWolneStanowiskoTaskbarVisible));
        }
    }
    private bool _isWolneStanowiskoWindowMaximized;
    public bool IsWolneStanowiskoWindowMaximized
    {
        get => _isWolneStanowiskoWindowMaximized;
        set
        {
            if (!SetProperty(ref _isWolneStanowiskoWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsWolneStanowiskoResizeGripVisible));
        }
    }
    public bool IsWolneStanowiskoResizeGripVisible => !IsWolneStanowiskoWindowMaximized;
    public string WolneStanowiskoWindowTitle => LocalizationService.Translate("Wolne stanowisko");

    public void OpenWolneStanowiskoWindow()
    {
        IsWolneStanowiskoWindowMinimized = false;
        IsWolneStanowiskoWindowMaximized = false;
        IsWolneStanowiskoWindowOpen = true;
        OnWolneStanowiskoOpened();
    }
    public void CloseWolneStanowiskoWindow()
    {
        IsWolneStanowiskoWindowOpen = false;
        IsWolneStanowiskoWindowMinimized = false;
        IsWolneStanowiskoWindowMaximized = false;
    }
    public void MinimizeWolneStanowiskoWindow()
    {
        if (!IsWolneStanowiskoWindowOpen) return;
        IsWolneStanowiskoWindowMinimized = true;
        IsWolneStanowiskoWindowMaximized = false;
    }
    public void RestoreWolneStanowiskoWindow()
    {
        if (!IsWolneStanowiskoWindowOpen) return;
        IsWolneStanowiskoWindowMinimized = false;
    }

    // ========== Wcięcie przestrzenne ==========
    private bool _isWcieciePrzestrzenneWindowOpen;
    public bool IsWcieciePrzestrzenneWindowOpen
    {
        get => _isWcieciePrzestrzenneWindowOpen;
        private set
        {
            if (!SetProperty(ref _isWcieciePrzestrzenneWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsWcieciePrzestrzenneWindowVisible));
            OnPropertyChanged(nameof(IsWcieciePrzestrzenneTaskbarVisible));
        }
    }
    public bool IsWcieciePrzestrzenneWindowVisible => IsWcieciePrzestrzenneWindowOpen && !IsWcieciePrzestrzenneWindowMinimized;
    public bool IsWcieciePrzestrzenneTaskbarVisible => IsWcieciePrzestrzenneWindowOpen && IsWcieciePrzestrzenneWindowMinimized;
    private bool _isWcieciePrzestrzenneWindowMinimized;
    public bool IsWcieciePrzestrzenneWindowMinimized
    {
        get => _isWcieciePrzestrzenneWindowMinimized;
        set
        {
            if (!SetProperty(ref _isWcieciePrzestrzenneWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsWcieciePrzestrzenneWindowVisible));
            OnPropertyChanged(nameof(IsWcieciePrzestrzenneTaskbarVisible));
        }
    }
    private bool _isWcieciePrzestrzenneWindowMaximized;
    public bool IsWcieciePrzestrzenneWindowMaximized
    {
        get => _isWcieciePrzestrzenneWindowMaximized;
        set
        {
            if (!SetProperty(ref _isWcieciePrzestrzenneWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsWcieciePrzestrzenneResizeGripVisible));
        }
    }
    public bool IsWcieciePrzestrzenneResizeGripVisible => !IsWcieciePrzestrzenneWindowMaximized;
    public string WcieciePrzestrzenneWindowTitle => LocalizationService.Translate("Wcięcie przestrzenne");

    public void OpenWcieciePrzestrzenneWindow()
    {
        IsWcieciePrzestrzenneWindowMinimized = false;
        IsWcieciePrzestrzenneWindowMaximized = false;
        IsWcieciePrzestrzenneWindowOpen = true;
        OnWcieciePrzestrzenneOpened();
    }
    public void CloseWcieciePrzestrzenneWindow()
    {
        IsWcieciePrzestrzenneWindowOpen = false;
        IsWcieciePrzestrzenneWindowMinimized = false;
        IsWcieciePrzestrzenneWindowMaximized = false;
    }
    public void MinimizeWcieciePrzestrzenneWindow()
    {
        if (!IsWcieciePrzestrzenneWindowOpen) return;
        IsWcieciePrzestrzenneWindowMinimized = true;
        IsWcieciePrzestrzenneWindowMaximized = false;
    }
    public void RestoreWcieciePrzestrzenneWindow()
    {
        if (!IsWcieciePrzestrzenneWindowOpen) return;
        IsWcieciePrzestrzenneWindowMinimized = false;
    }

    // ========== Fotogrametryczne wcięcie przestrzenne ==========
    private bool _isFotoWcieciePrzestrzenneWindowOpen;
    public bool IsFotoWcieciePrzestrzenneWindowOpen
    {
        get => _isFotoWcieciePrzestrzenneWindowOpen;
        private set
        {
            if (!SetProperty(ref _isFotoWcieciePrzestrzenneWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsFotoWcieciePrzestrzenneWindowVisible));
            OnPropertyChanged(nameof(IsFotoWcieciePrzestrzenneTaskbarVisible));
        }
    }
    public bool IsFotoWcieciePrzestrzenneWindowVisible => IsFotoWcieciePrzestrzenneWindowOpen && !IsFotoWcieciePrzestrzenneWindowMinimized;
    public bool IsFotoWcieciePrzestrzenneTaskbarVisible => IsFotoWcieciePrzestrzenneWindowOpen && IsFotoWcieciePrzestrzenneWindowMinimized;
    private bool _isFotoWcieciePrzestrzenneWindowMinimized;
    public bool IsFotoWcieciePrzestrzenneWindowMinimized
    {
        get => _isFotoWcieciePrzestrzenneWindowMinimized;
        set
        {
            if (!SetProperty(ref _isFotoWcieciePrzestrzenneWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsFotoWcieciePrzestrzenneWindowVisible));
            OnPropertyChanged(nameof(IsFotoWcieciePrzestrzenneTaskbarVisible));
        }
    }
    private bool _isFotoWcieciePrzestrzenneWindowMaximized;
    public bool IsFotoWcieciePrzestrzenneWindowMaximized
    {
        get => _isFotoWcieciePrzestrzenneWindowMaximized;
        set
        {
            if (!SetProperty(ref _isFotoWcieciePrzestrzenneWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsFotoWcieciePrzestrzenneResizeGripVisible));
        }
    }
    public bool IsFotoWcieciePrzestrzenneResizeGripVisible => !IsFotoWcieciePrzestrzenneWindowMaximized;
    public string FotoWcieciePrzestrzenneWindowTitle => LocalizationService.Translate("Fotogrametryczne wcięcie przestrzenne");

    public void OpenFotoWcieciePrzestrzenneWindow()
    {
        IsFotoWcieciePrzestrzenneWindowMinimized = false;
        IsFotoWcieciePrzestrzenneWindowMaximized = false;
        IsFotoWcieciePrzestrzenneWindowOpen = true;
        OnFotoWcieciePrzestrzenneOpened();
    }
    public void CloseFotoWcieciePrzestrzenneWindow()
    {
        IsFotoWcieciePrzestrzenneWindowOpen = false;
        IsFotoWcieciePrzestrzenneWindowMinimized = false;
        IsFotoWcieciePrzestrzenneWindowMaximized = false;
    }
    public void MinimizeFotoWcieciePrzestrzenneWindow()
    {
        if (!IsFotoWcieciePrzestrzenneWindowOpen) return;
        IsFotoWcieciePrzestrzenneWindowMinimized = true;
        IsFotoWcieciePrzestrzenneWindowMaximized = false;
    }
    public void RestoreFotoWcieciePrzestrzenneWindow()
    {
        if (!IsFotoWcieciePrzestrzenneWindowOpen) return;
        IsFotoWcieciePrzestrzenneWindowMinimized = false;
    }

    // ========== Redukcje odległości ==========
    private bool _isRedukcjeWindowOpen;
    public bool IsRedukcjeWindowOpen
    {
        get => _isRedukcjeWindowOpen;
        private set
        {
            if (!SetProperty(ref _isRedukcjeWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsRedukcjeWindowVisible));
            OnPropertyChanged(nameof(IsRedukcjeTaskbarVisible));
        }
    }
    public bool IsRedukcjeWindowVisible => IsRedukcjeWindowOpen && !IsRedukcjeWindowMinimized;
    public bool IsRedukcjeTaskbarVisible => IsRedukcjeWindowOpen && IsRedukcjeWindowMinimized;
    private bool _isRedukcjeWindowMinimized;
    public bool IsRedukcjeWindowMinimized
    {
        get => _isRedukcjeWindowMinimized;
        set
        {
            if (!SetProperty(ref _isRedukcjeWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsRedukcjeWindowVisible));
            OnPropertyChanged(nameof(IsRedukcjeTaskbarVisible));
        }
    }
    private bool _isRedukcjeWindowMaximized;
    public bool IsRedukcjeWindowMaximized
    {
        get => _isRedukcjeWindowMaximized;
        set
        {
            if (!SetProperty(ref _isRedukcjeWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsRedukcjeResizeGripVisible));
        }
    }
    public bool IsRedukcjeResizeGripVisible => !IsRedukcjeWindowMaximized;
    public string RedukcjeWindowTitle => LocalizationService.Translate("Redukcje odległości");

    public void OpenRedukcjeWindow()
    {
        IsRedukcjeWindowMinimized = false;
        IsRedukcjeWindowMaximized = false;
        IsRedukcjeWindowOpen = true;
        OnRedukcjeOpened();
    }
    public void CloseRedukcjeWindow()
    {
        IsRedukcjeWindowOpen = false;
        IsRedukcjeWindowMinimized = false;
        IsRedukcjeWindowMaximized = false;
    }
    public void MinimizeRedukcjeWindow()
    {
        if (!IsRedukcjeWindowOpen) return;
        IsRedukcjeWindowMinimized = true;
        IsRedukcjeWindowMaximized = false;
    }
    public void RestoreRedukcjeWindow()
    {
        if (!IsRedukcjeWindowOpen) return;
        IsRedukcjeWindowMinimized = false;
    }

    public void RefreshCalcModulesLocalization()
    {
        OnPropertyChanged(nameof(DomiarWindowTitle));
        OnPropertyChanged(nameof(WciecieWsteczWindowTitle));
        OnPropertyChanged(nameof(PrzeciecieWindowTitle));
        OnPropertyChanged(nameof(HelmertWindowTitle));
        OnPropertyChanged(nameof(ObjetosciWindowTitle));
        OnPropertyChanged(nameof(NiwelacjaWindowTitle));
        OnPropertyChanged(nameof(TachymetriaWindowTitle));
        OnPropertyChanged(nameof(DomiarHWindowTitle));
        OnPropertyChanged(nameof(KalibracjaGnssWindowTitle));
        OnPropertyChanged(nameof(RaportyWindowTitle));
        OnPropertyChanged(nameof(AnalizaDokladnosciowaWindowTitle));
        OnPropertyChanged(nameof(AnalizaStatystycznaWindowTitle));
        OnPropertyChanged(nameof(AccConfidenceOptions));
        OnPropertyChanged(nameof(SelectedAccConfidence));
        OnPropertyChanged(nameof(KontrolaKatowWindowTitle));
        OnPropertyChanged(nameof(WolneStanowiskoWindowTitle));
        OnPropertyChanged(nameof(WcieciePrzestrzenneWindowTitle));
        OnPropertyChanged(nameof(FotoWcieciePrzestrzenneWindowTitle));
        OnPropertyChanged(nameof(RedukcjeWindowTitle));
        OnPropertyChanged(nameof(DomiarModeOptions));
        OnPropertyChanged(nameof(SelectedDomiarMode));
        OnPropertyChanged(nameof(DomiarSideOptions));
        OnPropertyChanged(nameof(SelectedDomiarSide));
        OnPropertyChanged(nameof(WciecieWsteczModeOptions));
        OnPropertyChanged(nameof(SelectedWciecieWsteczMode));
        OnPropertyChanged(nameof(PrzeciecieModeOptions));
        OnPropertyChanged(nameof(SelectedPrzeciecieMode));
        OnPropertyChanged(nameof(HelmertModeOptions));
        OnPropertyChanged(nameof(SelectedHelmertMode));
        OnPropertyChanged(nameof(KalibracjaModeOptions));
        OnPropertyChanged(nameof(SelectedKalibracjaMode));
        OnPropertyChanged(nameof(DomiarHModeOptions));
        OnPropertyChanged(nameof(SelectedDomiarHMode));
        OnPropertyChanged(nameof(WolneStanowiskoModeOptions));
        OnPropertyChanged(nameof(SelectedWolneStanowiskoMode));
        OnPropertyChanged(nameof(FreeStationObsKindOptions));
        OnPropertyChanged(nameof(WcieciePrzestrzenneModeOptions));
        OnPropertyChanged(nameof(SelectedWcieciePrzestrzenneMode));
        OnPropertyChanged(nameof(RedukcjeInclineModeOptions));
        OnPropertyChanged(nameof(SelectedRedukcjeInclineMode));
        OnPropertyChanged(nameof(CalcAngleUnitOptions));
        OnPropertyChanged(nameof(SelectedCalcAngleUnit));
        OnPropertyChanged(nameof(CalcPointChoices));
        RefreshNewModulesLocalization();
    }

    public string[] CalcPointChoices => Points.Select(p => p.Number).ToArray();

    private static readonly string[] CalcAngleUnitKeys = ["Gony", "Stopnie"];
    public IReadOnlyList<string> CalcAngleUnitOptions =>
        CalcAngleUnitKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedCalcAngleUnit = CalcAngleUnitKeys[0];
    public string SelectedCalcAngleUnit
    {
        get => LocalizationService.Translate(_selectedCalcAngleUnit);
        set
        {
            string key = CalcAngleUnitKeys.FirstOrDefault(u =>
                u == value || LocalizationService.Translate(u) == value) ?? CalcAngleUnitKeys[0];
            if (SetProperty(ref _selectedCalcAngleUnit, key))
                RecalculateActiveCalcPreviews();
        }
    }
    private bool UseGons => _selectedCalcAngleUnit == "Gony";

    private static string Fmt(double v) =>
        LocalizationService.FormatCoordinate(v.ToString("R", CultureInfo.InvariantCulture));

    private void RecalculateActiveCalcPreviews()
    {
        if (IsDomiarWindowOpen) RecalculateDomiar();
        if (IsWciecieWsteczWindowOpen) RecalculateWciecieWstecz();
        if (IsPrzeciecieWindowOpen) RecalculatePrzeciecie();
        if (IsTachymetriaWindowOpen) RecalculateTachymetria();
        if (IsDomiarHWindowOpen) RecalculateDomiarH();
        if (IsRedukcjeWindowOpen) RecalculateRedukcje();
        if (IsKalkulatorGeoWindowOpen) RecalculateKalkulatorGeo();
    }

    private void ApplyPointXY(string? number, Action<string, string> apply)
    {
        if (string.IsNullOrWhiteSpace(number)) return;
        SurveyPoint? p = Points.FirstOrDefault(c => string.Equals(c.Number, number, StringComparison.Ordinal));
        if (p is null) return;
        apply(LocalizationService.FormatCoordinate(p.X), LocalizationService.FormatCoordinate(p.Y));
    }

    private void ApplyPointXYH(string? number, Action<string, string, string> apply)
    {
        if (string.IsNullOrWhiteSpace(number)) return;
        SurveyPoint? p = Points.FirstOrDefault(c => string.Equals(c.Number, number, StringComparison.Ordinal));
        if (p is null) return;
        apply(
            LocalizationService.FormatCoordinate(p.X),
            LocalizationService.FormatCoordinate(p.Y),
            string.IsNullOrWhiteSpace(p.H) ? "" : LocalizationService.FormatCoordinate(p.H));
    }

    private bool TryAddResultPoint(string number, string x, string y, string h, string code, string operation, string detail)
    {
        if (string.IsNullOrWhiteSpace(number))
            return false;
        if (Points.Any(p => string.Equals(p.Number, number.Trim(), StringComparison.Ordinal)))
            return false;
        if (!TryNormalizeCoordinate(x, out string nx) || !TryNormalizeCoordinate(y, out string ny))
            return false;
        string nh = "";
        if (!string.IsNullOrWhiteSpace(h))
        {
            if (!TryNormalizeCoordinate(h, out nh))
                return false;
        }
        var point = new SurveyPoint(number.Trim(), nx, ny, nh, code.Trim());
        Points.Add(point);
        if (!SavePoints(CreateOperationHistoryEntry(operation, detail, new { Point = point })))
        {
            Points.Remove(point);
            return false;
        }
        IsPointListOpen = true;
        IsPointListMinimized = false;
        return true;
    }
}
