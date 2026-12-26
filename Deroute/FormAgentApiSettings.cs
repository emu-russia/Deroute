using System;
using System.Drawing;
using System.Windows.Forms;
using DerouteSharp.Agent;

namespace DerouteSharp
{
	public class FormAgentApiSettings : Form
	{
		private CheckBox enabledCheck;
		private NumericUpDown portBox;
		private TextBox keyBox;
		private Label endpointLabel;
		private Button okButton;
		private Button cancelButton;

		public AgentApiConfig ResultConfig { get; private set; }

		public FormAgentApiSettings(AgentApiConfig current)
		{
			ResultConfig = current != null ? current.Clone() : new AgentApiConfig();

			Text = "Agent API settings";
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(540, 290);
			AutoScaleMode = AutoScaleMode.Font;

			var intro = new Label
			{
				Text = "Local HTTP API for external agents. The server listens on 127.0.0.1 only.",
				Location = new Point(16, 14),
				AutoSize = true,
			};
			Controls.Add(intro);

			enabledCheck = new CheckBox
			{
				Text = "Enable agent API",
				Location = new Point(16, 42),
				AutoSize = true,
				Checked = ResultConfig.Enabled,
			};
			enabledCheck.CheckedChanged += delegate { UpdateEndpointLabel(); };
			Controls.Add(enabledCheck);

			var portLabel = new Label
			{
				Text = "Port:",
				Location = new Point(16, 78),
				AutoSize = true,
			};
			Controls.Add(portLabel);

			portBox = new NumericUpDown
			{
				Location = new Point(112, 74),
				Width = 100,
				Minimum = 1024,
				Maximum = 65535,
				Value = Math.Max(1024, Math.Min(65535, ResultConfig.Port)),
			};
			portBox.ValueChanged += delegate { UpdateEndpointLabel(); };
			Controls.Add(portBox);

			var endpointHint = new Label
			{
				Text = "Endpoint:",
				Location = new Point(240, 78),
				AutoSize = true,
			};
			Controls.Add(endpointHint);

			endpointLabel = new Label
			{
				Location = new Point(305, 78),
				AutoSize = true,
				ForeColor = Color.DarkSlateGray,
			};
			Controls.Add(endpointLabel);

			var keyLabel = new Label
			{
				Text = "API key:",
				Location = new Point(16, 114),
				AutoSize = true,
			};
			Controls.Add(keyLabel);

			keyBox = new TextBox
			{
				Location = new Point(112, 110),
				Width = 300,
				Text = ResultConfig.ApiKey ?? "",
			};
			Controls.Add(keyBox);

			var generateButton = new Button
			{
				Text = "Generate",
				Location = new Point(420, 108),
				Width = 104,
				Height = 27,
			};
			generateButton.Click += delegate
			{
				keyBox.Text = AgentConfigStore.GenerateApiKey();
			};
			Controls.Add(generateButton);

			var authHint = new Label
			{
				Text = "Every request must send:  Authorization: Bearer <API key>   (or  X-Api-Key: <API key>)",
				Location = new Point(16, 150),
				AutoSize = true,
			};
			Controls.Add(authHint);

			var infoText = new Label
			{
				Text = "The queue and journal are stored in: " + AgentPaths.DataDirectory,
				Location = new Point(16, 176),
				Size = new Size(510, 34),
				AutoEllipsis = true,
			};
			Controls.Add(infoText);

			var copyButton = new Button
			{
				Text = "Copy connection info",
				Location = new Point(16, 222),
				Width = 170,
				Height = 28,
			};
			copyButton.Click += delegate
			{
				try
				{
					Clipboard.SetText(BuildPreviewConfig().BuildConnectionInfo());
					MessageBox.Show(this, "Connection info copied to the clipboard.", "Agent API",
						MessageBoxButtons.OK, MessageBoxIcon.Information);
				}
				catch (Exception ex)
				{
					MessageBox.Show(this, "Failed to copy connection info: " + ex.Message, "Agent API",
						MessageBoxButtons.OK, MessageBoxIcon.Error);
				}
			};
			Controls.Add(copyButton);

			okButton = new Button
			{
				Text = "OK",
				Location = new Point(344, 246),
				Width = 84,
				Height = 28,
			};
			okButton.Click += OkButton_Click;
			Controls.Add(okButton);

			cancelButton = new Button
			{
				Text = "Cancel",
				Location = new Point(438, 246),
				Width = 84,
				Height = 28,
			};
			cancelButton.DialogResult = DialogResult.Cancel;
			Controls.Add(cancelButton);

			AcceptButton = okButton;
			CancelButton = cancelButton;

			UpdateEndpointLabel();
		}

		private AgentApiConfig BuildPreviewConfig()
		{
			return new AgentApiConfig
			{
				Enabled = enabledCheck.Checked,
				Port = (int)portBox.Value,
				ApiKey = (keyBox.Text ?? "").Trim(),
			};
		}

		private void UpdateEndpointLabel()
		{
			AgentApiConfig preview = BuildPreviewConfig();
			endpointLabel.Text = preview.Endpoint;
			endpointLabel.ForeColor = enabledCheck.Checked ? Color.DarkGreen : Color.Gray;
		}

		private void OkButton_Click(object sender, EventArgs e)
		{
			AgentApiConfig next = BuildPreviewConfig();
			if (next.ApiKey.Length == 0)
				next.ApiKey = AgentConfigStore.GenerateApiKey();

			ResultConfig = next;
			DialogResult = DialogResult.OK;
			Close();
		}
	}
}
