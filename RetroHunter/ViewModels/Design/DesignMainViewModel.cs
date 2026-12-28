using System;
using System.Collections.ObjectModel;
using System.Net.Http;
using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Services;

namespace RetroHunter.ViewModels.Design;

public class DesignMainViewModel : MainViewModel
{
    public DesignMainViewModel()
    {
        _dbContext = new DbContext();
        _settingsManager = new SettingsManager(null);
        _raClient = new RaClient(_settingsManager);
        _imageLoader = new ImageLoader(new HttpClient());

        var companyList = new ObservableCollection<GameSystemCompanyViewModel>();
        foreach (var company in Enum.GetValues<GameSystemCompany>())
            companyList.Add(new GameSystemCompanyViewModel(this, company, []));
        CompanyList = companyList;
    }
}
