using Client;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var launcher = new LauncherForm();
        if (launcher.ShowDialog() != DialogResult.OK) return;

        var api = new ClinicClient(launcher.Host, launcher.Port);
        Form form = launcher.Role switch
        {
            "RECEPTION" => new ReceptionForm(api),
            "P1" => new Room1Form(api),
            "P2" => new Room23Form(api, "P2"),
            "P3" => new Room23Form(api, "P3"),
            _ => new PharmacyForm(api)
        };
        Application.Run(form);
    }
}