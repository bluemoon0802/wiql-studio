namespace WiqlStudio.App;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new MainPage()) { Title = "WIQL Studio", Width = 1280, Height = 800 };
}
