using System;
using System.Collections.ObjectModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Services;

namespace RetroHunter.ViewModels.Design;

public class DesignMainViewModel : MainViewModel
{
    public DesignMainViewModel()
    {
        var collection = new ServiceCollection();
        collection.AddLogging(builder => builder.AddConsole());
        _serviceProvier = collection.BuildServiceProvider();

        _dbContext = new DbContext();
        _settingsManager = new SettingsManager(null);
        _raClient = new RaClient(_settingsManager);

        var companyList = new ObservableCollection<GameSystemCompanyViewModel>();
        foreach (var company in Enum.GetValues<GameSystemCompany>())
            companyList.Add(new GameSystemCompanyViewModel(this, company, []));
        CompanyList = companyList;
    }
}