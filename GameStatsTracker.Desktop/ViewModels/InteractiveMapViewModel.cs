using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameStatsTracker.Games.Gta3De.Models;
using GameStatsTracker.Games.Gta3De.Services;
using System.Collections.ObjectModel;
using System.Linq;

namespace GameStatsTracker.Desktop.ViewModels;

public partial class InteractiveMapViewModel : ObservableObject
{
    private readonly HiddenPackageService _packageService;

    [ObservableProperty]
    private int collectedCount;

    [ObservableProperty]
    private int totalCount;

    [ObservableProperty]
    private string progressText = "";

    public ObservableCollection<HiddenPackageItemViewModel> Packages { get; }

    public InteractiveMapViewModel()
    {
        _packageService = new HiddenPackageService();
        Packages = new ObservableCollection<HiddenPackageItemViewModel>();

        LoadPackages();
    }

    private void LoadPackages()
    {
        var allPackages = _packageService.GetAllPackages();
        TotalCount = allPackages.Count;

        Packages.Clear();
        foreach (var package in allPackages)
        {
            Packages.Add(new HiddenPackageItemViewModel(package, OnPackageChanged));
        }

        UpdateProgress();
    }

    private void OnPackageChanged(int packageId, bool isCollected)
    {
        if (isCollected)
        {
            _packageService.MarkAsCollected(packageId);
        }

        UpdateProgress();
    }

    private void UpdateProgress()
    {
        CollectedCount = Packages.Count(p => p.IsCollected);
        ProgressText = $"Собрано: {CollectedCount} / {TotalCount}";
    }

    [RelayCommand]
    private void ResetAll()
    {
        _packageService.ResetAll();
        foreach (var package in Packages)
        {
            package.IsCollected = false;
        }
        UpdateProgress();
    }
}

public partial class HiddenPackageItemViewModel : ObservableObject
{
    private readonly Action<int, bool> _changedAction;

    public int Id { get; }
    public string Title { get; }
    public string Description { get; }
    public double Latitude { get; }
    public double Longitude { get; }

    [ObservableProperty]
    private bool isCollected;

    public HiddenPackageItemViewModel(
        HiddenPackage package,
        Action<int, bool> changedAction)
    {
        Id = package.Id;
        Title = package.Title;
        Description = package.Description;
        Latitude = package.Latitude;
        Longitude = package.Longitude;
        IsCollected = package.IsCollected;
        _changedAction = changedAction;
    }

    partial void OnIsCollectedChanged(bool value)
    {
        _changedAction(Id, value);
    }
}
