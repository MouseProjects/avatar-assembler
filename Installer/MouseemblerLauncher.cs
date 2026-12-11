// Mouseembler.exe: starts the Mouseembler window (App\Mouseembler.ps1) with Windows PowerShell, without a console window.
// Built by the release workflow with the C# compiler that ships with Windows (.NET Framework 4).
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Miffin's Avatar Mouseembler")]
[assembly: AssemblyProduct("Miffin's Avatar Mouseembler")]

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string script = Path.Combine(dir, "App", "Mouseembler.ps1");
        if (!File.Exists(script))
        {
            MessageBox.Show("Mouseembler is missing " + script + ". Please reinstall it.", "Miffin's Avatar Mouseembler");
            return 1;
        }
        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        string extra = "";
        foreach (string a in args) extra += " \"" + a.Replace("\"", "\\\"") + "\"";
        var psi = new ProcessStartInfo(ps, "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File \"" + script + "\"" + extra);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WorkingDirectory = dir;
        Process.Start(psi);
        return 0;
    }
}
