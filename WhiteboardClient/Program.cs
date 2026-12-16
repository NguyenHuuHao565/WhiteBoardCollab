using WhiteboardClient.Forms;

namespace WhiteboardClient;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        while (true)
        {
            using var connectForm = new ConnectForm();
            if (connectForm.ShowDialog() != DialogResult.OK ||
                connectForm.ConnectedClient == null ||
                connectForm.InitialRoomState == null)
            {
                break;
            }

            using var mainForm = new MainForm(connectForm.ConnectedClient, connectForm.InitialRoomState);
            Application.Run(mainForm);
        }
    }
}
