using BikeNav.Core;

namespace BikeNav.App;

/// <summary>
/// Walks one customer through making their own key. Google requires the customer to add billing and
/// accept its terms personally, so no app can do these steps for them.
/// </summary>
public class GoogleKeyPage : ContentPage
{
    readonly Entry _key = new() { Placeholder = "Paste your key (starts with AIza)", IsPassword = true };
    readonly Label _state = new() { FontSize = 15 };

    public GoogleKeyPage()
    {
        Title = "Create Google API";
        BackgroundColor = Theme.Panel;
        SafeAreaEdges = SafeAreaEdges.Container;
        (_key.TextColor, _key.PlaceholderColor, _state.TextColor) = (Colors.White, Theme.Muted, Theme.Accent);
        var ios = DeviceInfo.Platform == DevicePlatform.iOS;
        var list = new VerticalStackLayout { Padding = 18, Spacing = 12 };

        list.Add(new Label { TextColor = Colors.White, Text = "Use your own free Google Maps", FontSize = 24, FontAttributes = FontAttributes.Bold });
        list.Add(new Label
        {
            TextColor = Colors.White,
            Text = "You need a Google account and a payment card. Google gives free trips every month, " +
                   "then charges your card. The app stops at " + Config.GoogleTripsPerMonth + " trips a month on this phone.",
        });

        Step(list, 1, "Create a project", "Sign in and give the project any name.",
            "Open projects", "https://console.cloud.google.com/projectcreate");
        Step(list, 2, "Add billing", "Google needs a card, even for free use.",
            "Open billing", "https://console.cloud.google.com/projectselector/billing");
        Step(list, 3, "Turn on the APIs", ios
                ? "Find and enable these two: Navigation SDK and Maps SDK for iOS."
                : "Find and enable these two: Navigation SDK and Maps SDK for Android.",
            "Open API list", "https://console.cloud.google.com/google/maps-apis/api-list");
        Step(list, 4, "Create the key", "Tap Create credentials, then API key. Under API restrictions, keep only the two APIs from step 3.",
            "Open keys", "https://console.cloud.google.com/projectselector/google/maps-apis/credentials");
        Step(list, 5, "Set your own limit", "Open Navigation SDK and set requests per day to 30. This stops surprise bills.",
            "Open limits", "https://console.cloud.google.com/google/maps-apis/quotas");

        list.Add(Heading("6. Paste the key here"));
        list.Add(_key);
        var save = new Button { Text = "Save key", BackgroundColor = Theme.Accent, TextColor = Colors.Black };
        var remove = new Button { Text = "Remove key", BackgroundColor = Colors.Transparent, TextColor = Color.FromArgb("#FF8A80") };
        list.Add(save);
        list.Add(_state);
        list.Add(remove);
        list.Add(new Label { TextColor = Colors.White, Text = "The key stays in this phone's secure storage. Never share it: anyone who has it can spend on your card.", FontSize = 14 });
        list.Add(Heading("Extra safety: lock the key to this app"));
        list.Add(new Label { TextColor = Colors.White, Text = "In step 4, under Application restrictions, choose " + (ios ? "iOS apps" : "Android apps") + " and enter:", FontSize = 14 });
        list.Add(new Label { TextColor = Colors.White, Text = AppIdentity.Text, FontSize = 14 });
        var copy = new Button { Text = "Copy app details", BackgroundColor = Theme.Idle, TextColor = Colors.White };
        copy.Clicked += async (_, _) => { await Clipboard.Default.SetTextAsync(AppIdentity.Text); copy.Text = "Copied"; };
        list.Add(copy);
        Content = new ScrollView { Content = list };

        save.Clicked += async (_, _) =>
        {
            if (!GoogleKey.LooksValid(_key.Text)) { _state.Text = "That is not a full Google key. Copy it again."; return; }
            await KeyStore.SetAsync(_key.Text);
            _key.Text = "";
            await ShowAsync();
        };
        remove.Clicked += async (_, _) => { KeyStore.Remove(); await ShowAsync(); };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ShowAsync();
    }

    async Task ShowAsync() => _state.Text = await KeyStore.GetAsync() is null
        ? "No key saved."
        : $"Key saved. {KeyStore.Trips.Used} of {KeyStore.Trips.Limit} trips used this month. Google checks the key on your first trip.";

    static Label Heading(string text) => new() { Text = text, TextColor = Colors.White, FontSize = 18, FontAttributes = FontAttributes.Bold };

    static void Step(VerticalStackLayout list, int number, string title, string text, string button, string url)
    {
        list.Add(Heading($"{number}. {title}"));
        list.Add(new Label { TextColor = Colors.White, Text = text });
        var open = new Button { Text = button, BackgroundColor = Theme.Idle, TextColor = Colors.White };
        open.Clicked += async (_, _) => await Browser.Default.OpenAsync(url, BrowserLaunchMode.External); // the user's own signed-in browser
        list.Add(open);
    }
}

/// <summary>What Google asks for when a key is locked to one app.</summary>
public static partial class AppIdentity
{
    public static partial string Text { get; }
}
