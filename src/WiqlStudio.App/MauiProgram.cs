using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Storage;
using Microsoft.Extensions.Logging;
using WiqlStudio.App.Services;
using WiqlStudio.Core;

namespace WiqlStudio.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().UseMauiCommunityToolkit();

        builder.Services.AddMauiBlazorWebView();
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        builder.Services.AddSingleton<SettingsStore>();
        builder.Services.AddSingleton<PatStore>();
        builder.Services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromMinutes(2) });
        builder.Services.AddSingleton<AdoOrganizationClient>();
        builder.Services.AddSingleton<MsalTokenProvider>();
        builder.Services.AddSingleton<AuthService>();
        builder.Services.AddSingleton<IAdoAuthenticator>(sp => sp.GetRequiredService<AuthService>());
        builder.Services.AddSingleton<WiqlClient>();
        builder.Services.AddSingleton<SavedQueryClient>();
        builder.Services.AddSingleton<WorkItemFieldClient>();
        builder.Services.AddSingleton<IFileSaver>(FileSaver.Default);

        return builder.Build();
    }
}
