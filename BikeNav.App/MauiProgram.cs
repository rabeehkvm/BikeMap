namespace BikeNav.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder().UseMauiApp<App>();
#if GOOGLE_NAV
        builder.ConfigureMauiHandlers(GoogleNavigation.Register);
#endif
        return builder.Build();
    }
}

public class App : Application
{
    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new NavigationPage(new MainPage())) { Title = "Bike Navigation" };
}
