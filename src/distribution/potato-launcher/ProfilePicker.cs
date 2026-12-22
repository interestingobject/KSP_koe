using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Koe.PotatoLauncher
{
    internal sealed class ProfilePicker : Form
    {
        internal static readonly string[] Profiles = { "Off", "V512R2048", "V256R1024", "V128R1024" };
        private readonly ComboBox profiles = new ComboBox();
        internal string SelectedProfile => Profiles[profiles.SelectedIndex];

        internal ProfilePicker(string game, string selected)
        {
            Text = "Kerbal Space Program";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(420, 120);
            Icon = Icon.ExtractAssociatedIcon(Path.Combine(game, "KSP_x64.exe"));

            var label = new Label { Text = "Potato Mode", Location = new Point(14, 14), AutoSize = true };
            profiles.DropDownStyle = ComboBoxStyle.DropDownList;
            profiles.Location = new Point(14, 37);
            profiles.Size = new Size(392, 25);
            profiles.Items.AddRange(new[] {
                "Off", "Rare Potato   ·   512 MiB VRAM / 2048 MiB RAM",
                "Epic Potato   ·   256 MiB VRAM / 1536 MiB RAM",
                "Legendary Potato   ·   128 MiB VRAM / 1024 MiB RAM"
            });
            profiles.SelectedIndex = Math.Max(0, Array.IndexOf(Profiles, selected));
            try { Launch.CheckCompatibility(game); }
            catch (Exception)
            {
                profiles.SelectedIndex = 0;
                profiles.Enabled = false;
                label.Text = "Potato Mode is only available on supported stock KSP.";
            }
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel,
                Location = new Point(210, 78), Size = new Size(91, 28) };
            var launch = new Button { Text = "Launch KSP", DialogResult = DialogResult.OK,
                Location = new Point(305, 78), Size = new Size(101, 28) };
            AcceptButton = launch;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { label, profiles, cancel, launch });
        }
    }
}
