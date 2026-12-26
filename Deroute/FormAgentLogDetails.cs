using System;
using System.Drawing;
using System.Windows.Forms;

namespace DerouteSharp
{
	/// <summary>
	/// Resizable window with the complete text of a journal event. Used for large agent
	/// results and messages that do not fit into the journal list.
	/// </summary>
	public class FormAgentLogDetails : Form
	{
		private readonly TextBox textBox;
		private readonly Button copyButton;
		private readonly Timer copiedTimer;

		public FormAgentLogDetails(string title, string text)
		{
			Text = string.IsNullOrEmpty(title) ? "Journal event" : title;
			Size = new Size(920, 640);
			MinimumSize = new Size(560, 360);
			StartPosition = FormStartPosition.CenterParent;
			ShowInTaskbar = false;
			MinimizeBox = false;
			KeyPreview = true;

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 2,
				Padding = new Padding(8, 8, 8, 8),
			};
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			textBox = new TextBox
			{
				Dock = DockStyle.Fill,
				Multiline = true,
				ReadOnly = true,
				WordWrap = false,
				ScrollBars = ScrollBars.Both,
				MaxLength = 0,
				BackColor = SystemColors.Window,
				Font = new Font("Consolas", 9.5F),
				Text = text ?? "",
				Margin = new Padding(0, 0, 0, 6),
			};
			layout.Controls.Add(textBox, 0, 0);

			var buttons = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				AutoSize = true,
				WrapContents = false,
				FlowDirection = FlowDirection.RightToLeft,
				Margin = new Padding(0),
			};

			var closeButton = new Button
			{
				Text = "Close",
				AutoSize = true,
				DialogResult = DialogResult.OK,
				Margin = new Padding(4, 0, 0, 0),
			};
			closeButton.Click += delegate { Close(); };
			buttons.Controls.Add(closeButton);

			copyButton = new Button
			{
				Text = "Copy text",
				AutoSize = true,
				Margin = new Padding(4, 0, 0, 0),
			};
			copyButton.Click += CopyButton_Click;
			buttons.Controls.Add(copyButton);

			layout.Controls.Add(buttons, 0, 1);
			Controls.Add(layout);

			CancelButton = closeButton;
			KeyDown += delegate(object sender, KeyEventArgs e)
			{
				if (e.KeyCode == Keys.Escape)
				{
					e.SuppressKeyPress = true;
					Close();
				}
			};
			Shown += delegate
			{
				textBox.SelectionStart = 0;
				textBox.SelectionLength = 0;
				textBox.ScrollToCaret();
				textBox.Focus();
			};

			copiedTimer = new Timer { Interval = 1600 };
			copiedTimer.Tick += delegate
			{
				copiedTimer.Stop();
				copyButton.Text = "Copy text";
			};
		}

		private void CopyButton_Click(object sender, EventArgs e)
		{
			try
			{
				Clipboard.SetText(textBox.Text ?? "");
				copyButton.Text = "Copied!";
				copiedTimer.Stop();
				copiedTimer.Start();
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, "Failed to copy text: " + ex.Message, "Journal event",
					MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				copiedTimer.Dispose();
			base.Dispose(disposing);
		}
	}
}
