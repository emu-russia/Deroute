using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using DerouteSharp.Agent;

namespace DerouteSharp
{
	/// <summary>
	/// Modeless window: enter agent tasks, view the queue and the agent journal.
	/// </summary>
	public class FormAgentQueue : Form
	{
		private sealed class BufferedListView : ListView
		{
			public BufferedListView()
			{
				DoubleBuffered = true;
			}
		}

		private readonly FormMain main;
		private readonly AgentQueueStore store;
		private readonly ToolTip toolTip = new ToolTip();

		private TableLayoutPanel root;
		private Label apiStatusLabel;
		private CheckBox apiEnabledCheck;
		private Button apiSettingsButton;
		private Button copyInfoButton;

		private TextBox promptBox;
		private Label areaLabel;
		private Button pickAreaButton;
		private Button clearAreaButton;
		private Button addButton;

		private BufferedListView taskList;
		private TextBox taskDetailsBox;
		private Button cancelTaskButton;
		private Button requeueTaskButton;
		private Button deleteTaskButton;

		private BufferedListView journalList;
		private TextBox journalDetailsBox;
		private Button copyJournalButton;
		private Button openJournalButton;

		private AgentArea pendingArea;
		private bool refreshing;
		private bool syncingHeader;

		public FormAgentQueue(FormMain main)
		{
			this.main = main;
			this.store = main.AgentStore;

			InitializeUi();

			store.Changed += Store_Changed;
			Shown += delegate { promptBox.Focus(); };
			FormClosed += FormAgentQueue_FormClosed;

			RefreshAll();
			RefreshAgentHeader();
		}

		private void InitializeUi()
		{
			Text = "Agent Queue";
			StartPosition = FormStartPosition.CenterParent;
			MinimumSize = new Size(900, 620);
			Size = new Size(1080, 780);
			ShowInTaskbar = false;
			KeyPreview = true;
			AutoScaleMode = AutoScaleMode.Font;

			root = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 4,
				Padding = new Padding(8, 6, 8, 8),
			};
			root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
			root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
			root.RowStyles.Add(new RowStyle(SizeType.Absolute, 172F));
			root.RowStyles.Add(new RowStyle(SizeType.Percent, 56F));
			root.RowStyles.Add(new RowStyle(SizeType.Percent, 44F));
			Controls.Add(root);

			// ------------------------------------------------------------------ header
			var header = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 4,
				RowCount = 1,
				Margin = new Padding(0, 0, 0, 4),
			};
			header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
			header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

			apiStatusLabel = new Label
			{
				Dock = DockStyle.Fill,
				AutoEllipsis = true,
				TextAlign = ContentAlignment.MiddleLeft,
				Text = "API: not initialized",
				Margin = new Padding(0, 0, 8, 0),
			};
			header.Controls.Add(apiStatusLabel, 0, 0);

			apiEnabledCheck = new CheckBox
			{
				Text = "API enabled",
				AutoSize = true,
				Anchor = AnchorStyles.Left,
				Margin = new Padding(0, 7, 8, 0),
			};
			apiEnabledCheck.CheckedChanged += ApiEnabledCheck_CheckedChanged;
			header.Controls.Add(apiEnabledCheck, 1, 0);

			apiSettingsButton = new Button
			{
				Text = "API settings...",
				AutoSize = true,
				Anchor = AnchorStyles.Right,
				Margin = new Padding(0, 4, 4, 0),
			};
			apiSettingsButton.Click += delegate
			{
				main.ShowAgentApiSettings(this);
				RefreshAgentHeader();
			};
			header.Controls.Add(apiSettingsButton, 2, 0);

			copyInfoButton = new Button
			{
				Text = "Copy connection info",
				AutoSize = true,
				Anchor = AnchorStyles.Right,
				Margin = new Padding(0, 4, 0, 0),
			};
			copyInfoButton.Click += CopyInfoButton_Click;
			header.Controls.Add(copyInfoButton, 3, 0);

			root.Controls.Add(header, 0, 0);

			// ------------------------------------------------------------------ new task
			var newTaskGroup = new GroupBox
			{
				Text = "New task for agent",
				Dock = DockStyle.Fill,
				Padding = new Padding(8, 4, 8, 6),
			};
			var newTaskLayout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 3,
			};
			newTaskLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
			newTaskLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
			newTaskLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			newTaskLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			promptBox = new TextBox
			{
				Dock = DockStyle.Fill,
				Multiline = true,
				AcceptsReturn = true,
				ScrollBars = ScrollBars.Vertical,
				MaxLength = 100000,
				Margin = new Padding(0, 2, 0, 2),
			};
			promptBox.TextChanged += delegate { UpdateAddButton(); };
			promptBox.KeyDown += PromptBox_KeyDown;
			newTaskLayout.Controls.Add(promptBox, 0, 0);

			var areaFlow = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				AutoSize = true,
				WrapContents = false,
				FlowDirection = FlowDirection.LeftToRight,
				Margin = new Padding(0, 2, 0, 0),
			};
			areaFlow.Controls.Add(new Label
			{
				Text = "Area:",
				AutoSize = true,
				Margin = new Padding(0, 7, 2, 0),
			});
			areaLabel = new Label
			{
				Text = "Whole canvas",
				AutoSize = true,
				ForeColor = Color.DarkSlateGray,
				Margin = new Padding(0, 7, 12, 0),
			};
			areaFlow.Controls.Add(areaLabel);

			pickAreaButton = new Button
			{
				Text = "Select area by frame...",
				AutoSize = true,
				Margin = new Padding(0, 0, 4, 0),
			};
			pickAreaButton.Click += PickAreaButton_Click;
			areaFlow.Controls.Add(pickAreaButton);

			clearAreaButton = new Button
			{
				Text = "Whole canvas",
				AutoSize = true,
				Enabled = false,
			};
			clearAreaButton.Click += delegate
			{
				pendingArea = null;
				main.CancelAgentAreaSelection(this);
				RefreshAreaDisplay();
			};
			areaFlow.Controls.Add(clearAreaButton);
			newTaskLayout.Controls.Add(areaFlow, 0, 1);

			var addFlow = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				AutoSize = true,
				WrapContents = false,
				FlowDirection = FlowDirection.LeftToRight,
				Margin = new Padding(0, 2, 0, 0),
			};
			addButton = new Button
			{
				Text = "Add task to queue",
				AutoSize = true,
				Enabled = false,
			};
			addButton.Click += delegate { AddTaskFromUi(); };
			addFlow.Controls.Add(addButton);
			addFlow.Controls.Add(new Label
			{
				Text = "Ctrl+Enter adds the task from the prompt box",
				AutoSize = true,
				ForeColor = Color.Gray,
				Margin = new Padding(10, 8, 0, 0),
			});
			newTaskLayout.Controls.Add(addFlow, 0, 2);

			newTaskGroup.Controls.Add(newTaskLayout);
			root.Controls.Add(newTaskGroup, 0, 1);

			// ------------------------------------------------------------------ tasks
			var tasksGroup = new GroupBox
			{
				Text = "Task queue",
				Dock = DockStyle.Fill,
				Padding = new Padding(8, 4, 8, 6),
			};
			var tasksLayout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 3,
			};
			tasksLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
			tasksLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 56F));
			tasksLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 44F));
			tasksLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			taskList = new BufferedListView
			{
				Dock = DockStyle.Fill,
				View = View.Details,
				FullRowSelect = true,
				GridLines = true,
				HideSelection = false,
				MultiSelect = false,
				UseCompatibleStateImageBehavior = false,
				Margin = new Padding(0, 2, 0, 2),
			};
			taskList.Columns.Add("#", 42);
			taskList.Columns.Add("Status", 86);
			taskList.Columns.Add("Area", 150);
			taskList.Columns.Add("Agent", 95);
			taskList.Columns.Add("Updated", 72);
			taskList.Columns.Add("Prompt", 570);
			taskList.SelectedIndexChanged += delegate { if (!refreshing) UpdateTaskDetails(); };
			tasksLayout.Controls.Add(taskList, 0, 0);

			taskDetailsBox = new TextBox
			{
				Dock = DockStyle.Fill,
				Multiline = true,
				ReadOnly = true,
				ScrollBars = ScrollBars.Vertical,
				BackColor = SystemColors.Window,
				TabStop = false,
				MaxLength = 0,
				Margin = new Padding(0, 2, 0, 2),
			};
			tasksLayout.Controls.Add(taskDetailsBox, 0, 1);

			var taskButtons = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				AutoSize = true,
				WrapContents = false,
				FlowDirection = FlowDirection.RightToLeft,
				Margin = new Padding(0, 2, 0, 0),
			};
			deleteTaskButton = new Button { Text = "Delete task", AutoSize = true, Enabled = false };
			deleteTaskButton.Click += DeleteTaskButton_Click;
			taskButtons.Controls.Add(deleteTaskButton);

			requeueTaskButton = new Button { Text = "Return to queue", AutoSize = true, Enabled = false };
			requeueTaskButton.Click += RequeueTaskButton_Click;
			taskButtons.Controls.Add(requeueTaskButton);

			cancelTaskButton = new Button { Text = "Cancel task", AutoSize = true, Enabled = false };
			cancelTaskButton.Click += CancelTaskButton_Click;
			taskButtons.Controls.Add(cancelTaskButton);

			tasksLayout.Controls.Add(taskButtons, 0, 2);

			tasksGroup.Controls.Add(tasksLayout);
			root.Controls.Add(tasksGroup, 0, 2);

			// ------------------------------------------------------------------ journal
			var journalGroup = new GroupBox
			{
				Text = "Agent journal",
				Dock = DockStyle.Fill,
				Padding = new Padding(8, 4, 8, 6),
			};
			var journalLayout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 2,
				RowCount = 1,
			};
			journalLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57F));
			journalLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43F));
			journalLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

			journalList = new BufferedListView
			{
				Dock = DockStyle.Fill,
				View = View.Details,
				FullRowSelect = true,
				GridLines = true,
				HideSelection = false,
				MultiSelect = false,
				ShowItemToolTips = true,
				UseCompatibleStateImageBehavior = false,
				Margin = new Padding(0, 0, 4, 0),
			};
			journalList.Columns.Add("Time", 60);
			journalList.Columns.Add("#", 34);
			journalList.Columns.Add("Agent", 82);
			journalList.Columns.Add("Event", 88);
			journalList.Columns.Add("Message", 300);
			journalList.SelectedIndexChanged += delegate { if (!refreshing) UpdateJournalDetails(); };
			journalList.MouseDoubleClick += delegate(object sender, MouseEventArgs e)
			{
				if (journalList.HitTest(e.Location).Item != null)
					OpenSelectedJournalEntryWindow();
			};
			journalList.Resize += delegate { AdjustJournalColumns(); };
			toolTip.SetToolTip(journalList, "Click an event to read its full text. Double-click to open it in a separate window.");
			journalLayout.Controls.Add(journalList, 0, 0);

			var journalDetailLayout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 2,
				Margin = new Padding(4, 0, 0, 0),
			};
			journalDetailLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
			journalDetailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
			journalDetailLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			journalDetailsBox = new TextBox
			{
				Dock = DockStyle.Fill,
				Multiline = true,
				ReadOnly = true,
				ScrollBars = ScrollBars.Vertical,
				WordWrap = true,
				MaxLength = 0,
				BackColor = SystemColors.Window,
				Text = "Select an event in the journal to see its full text.",
				Margin = new Padding(0, 0, 0, 2),
			};
			journalDetailLayout.Controls.Add(journalDetailsBox, 0, 0);

			var journalButtons = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				AutoSize = true,
				WrapContents = false,
				FlowDirection = FlowDirection.RightToLeft,
				Margin = new Padding(0, 2, 0, 0),
			};
			openJournalButton = new Button { Text = "Open in window...", AutoSize = true, Enabled = false };
			openJournalButton.Click += delegate { OpenSelectedJournalEntryWindow(); };
			journalButtons.Controls.Add(openJournalButton);

			copyJournalButton = new Button { Text = "Copy text", AutoSize = true, Enabled = false };
			copyJournalButton.Click += CopyJournalDetailsButton_Click;
			journalButtons.Controls.Add(copyJournalButton);

			journalDetailLayout.Controls.Add(journalButtons, 0, 1);
			journalLayout.Controls.Add(journalDetailLayout, 1, 0);

			journalGroup.Controls.Add(journalLayout);
			root.Controls.Add(journalGroup, 0, 3);

			RefreshAreaDisplay();
		}

		// ------------------------------------------------------------------------------------
		// Refreshing UI from the store
		// ------------------------------------------------------------------------------------

		private void Store_Changed(object sender, EventArgs e)
		{
			if (IsDisposed || Disposing)
				return;

			if (InvokeRequired)
			{
				try { BeginInvoke(new Action(RefreshAll)); }
				catch { }
				return;
			}

			RefreshAll();
		}

		private int? SelectedTaskId
		{
			get
			{
				if (taskList.SelectedItems.Count == 0)
					return null;
				object tag = taskList.SelectedItems[0].Tag;
				if (tag is int)
					return (int)tag;
				return null;
			}
		}

		private long? SelectedJournalId
		{
			get
			{
				if (journalList.SelectedItems.Count == 0)
					return null;
				object tag = journalList.SelectedItems[0].Tag;
				if (tag is long)
					return (long)tag;
				return null;
			}
		}

		private void RefreshAll()
		{
			if (IsDisposed || Disposing || refreshing)
				return;

			refreshing = true;
			try
			{
				int? selected = SelectedTaskId;
				long? selectedJournal = SelectedJournalId;

				List<AgentTask> tasks = store.GetTasks();
				taskList.BeginUpdate();
				try
				{
					taskList.Items.Clear();
					foreach (AgentTask task in tasks)
					{
						var item = new ListViewItem(task.Id.ToString(CultureInfo.InvariantCulture));
						item.SubItems.Add(FormatStatus(task.Status));
						item.SubItems.Add(FormatAreaShort(task.Area));
						item.SubItems.Add(task.ClaimedBy ?? "-");
						item.SubItems.Add(FormatLocalTime(task.UpdatedAt, "HH:mm:ss"));
						item.SubItems.Add(FirstLine(task.Prompt));
						item.Tag = task.Id;
						taskList.Items.Add(item);
					}
				}
				finally
				{
					taskList.EndUpdate();
				}

				if (selected.HasValue)
					SelectTaskRow(selected.Value);
				if (taskList.SelectedItems.Count == 0 && taskList.Items.Count > 0)
					taskList.Items[0].Selected = true;

				List<AgentLogEntry> journal = store.GetJournal();
				journalList.BeginUpdate();
				try
				{
					journalList.Items.Clear();
					foreach (AgentLogEntry entry in journal)
					{
						var item = new ListViewItem(FormatLocalTime(entry.Timestamp, "HH:mm:ss"));
						item.SubItems.Add(entry.TaskId.HasValue ? entry.TaskId.Value.ToString(CultureInfo.InvariantCulture) : "");
						item.SubItems.Add(entry.Agent ?? "-");
						item.SubItems.Add(FormatKind(entry.Kind));
						item.SubItems.Add(AgentJson.Shorten(entry.Message, 500));
						item.ToolTipText = AgentJson.Shorten(entry.Message, 1200);
						item.Tag = entry.Id;
						if (entry.Level == "error")
							item.ForeColor = Color.Firebrick;
						else if (entry.Level == "warning")
							item.ForeColor = Color.DarkOrange;
						journalList.Items.Add(item);
					}
				}
				finally
				{
					journalList.EndUpdate();
				}

				if (selectedJournal.HasValue)
					SelectJournalRow(selectedJournal.Value);
				if (journalList.SelectedItems.Count == 0 && journalList.Items.Count > 0)
					journalList.EnsureVisible(journalList.Items.Count - 1);

				Dictionary<string, int> counts = store.GetCounts();
				int pending = counts["pending"];
				int inProgress = counts["inProgress"];
				Text = "Agent Queue" + (pending > 0 || inProgress > 0
					? " - " + pending + " pending, " + inProgress + " in progress"
					: "");
			}
			finally
			{
				refreshing = false;
			}

			UpdateTaskDetails();
			UpdateJournalDetails();
			RefreshAgentHeader();
		}

		private void SelectTaskRow(int taskId)
		{
			foreach (ListViewItem item in taskList.Items)
			{
				if (item.Tag is int && (int)item.Tag == taskId)
				{
					item.Selected = true;
					item.Focused = true;
					item.EnsureVisible();
					break;
				}
			}
		}

		private void SelectJournalRow(long entryId)
		{
			foreach (ListViewItem item in journalList.Items)
			{
				if (item.Tag is long && (long)item.Tag == entryId)
				{
					item.Selected = true;
					item.Focused = true;
					item.EnsureVisible();
					break;
				}
			}
		}

		private void AdjustJournalColumns()
		{
			if (journalList == null || journalList.Columns.Count < 5)
				return;

			int otherWidths = journalList.Columns[0].Width + journalList.Columns[1].Width +
				journalList.Columns[2].Width + journalList.Columns[3].Width;
			int messageWidth = journalList.ClientSize.Width - otherWidths - 4;
			if (messageWidth < 120)
				messageWidth = 120;
			if (journalList.Columns[4].Width != messageWidth)
				journalList.Columns[4].Width = messageWidth;
		}

		private void UpdateJournalDetails()
		{
			long? id = SelectedJournalId;
			AgentLogEntry entry = id.HasValue ? store.GetJournalEntry(id.Value) : null;

			if (entry == null)
			{
				journalDetailsBox.Text = "Select an event in the journal to see its full text.";
				journalDetailsBox.SelectionStart = 0;
				journalDetailsBox.SelectionLength = 0;
				copyJournalButton.Enabled = false;
				openJournalButton.Enabled = false;
				return;
			}

			journalDetailsBox.Text = BuildJournalDetailsText(entry);
			journalDetailsBox.SelectionStart = 0;
			journalDetailsBox.SelectionLength = 0;
			journalDetailsBox.ScrollToCaret();
			copyJournalButton.Enabled = true;
			openJournalButton.Enabled = true;
		}

		private string BuildJournalDetailsText(AgentLogEntry entry)
		{
			var sb = new StringBuilder();
			sb.Append("Journal event #").Append(entry.Id).AppendLine();
			sb.Append("Time: ").Append(FormatLocalTime(entry.Timestamp, "yyyy-MM-dd HH:mm:ss")).AppendLine();
			sb.Append("Task: ").Append(entry.TaskId.HasValue ? "#" + entry.TaskId.Value.ToString(CultureInfo.InvariantCulture) : "-").AppendLine();
			sb.Append("Agent: ").Append(entry.Agent ?? "-").AppendLine();
			sb.Append("Event: ").Append(entry.Kind ?? "").AppendLine();
			sb.Append("Level: ").Append(entry.Level ?? "info").AppendLine();
			sb.AppendLine();

			string message = entry.Message ?? "";
			AgentTask task = entry.TaskId.HasValue ? store.GetTask(entry.TaskId.Value) : null;

			if ((entry.Kind == "task.completed" || entry.Kind == "task.failed") && task != null)
			{
				string fullText = entry.Kind == "task.completed" ? task.Result : task.Error;
				sb.Append(entry.Kind == "task.completed" ? "Result:" : "Error:").AppendLine();
				sb.Append(message);

				// Older journal entries stored only a shortened result. Show the complete
				// value from the task in that case.
				if (!string.IsNullOrEmpty(fullText) && !message.Contains(fullText))
				{
					sb.AppendLine();
					sb.AppendLine();
					sb.Append(entry.Kind == "task.completed" ? "Full task result:" : "Full task error:").AppendLine();
					sb.Append(fullText);
				}
			}
			else
			{
				sb.Append("Message:").AppendLine();
				sb.Append(message);
			}

			if (task != null)
			{
				sb.AppendLine();
				sb.AppendLine();
				sb.Append("Task #").Append(task.Id.ToString(CultureInfo.InvariantCulture))
					.Append(": ").Append(FormatStatus(task.Status))
					.Append(" | Claimed by: ").Append(task.ClaimedBy ?? "-")
					.Append(" | Attempts: ").Append(task.Attempts.ToString(CultureInfo.InvariantCulture));
			}

			return sb.ToString();
		}

		private void OpenSelectedJournalEntryWindow()
		{
			long? id = SelectedJournalId;
			if (!id.HasValue)
				return;

			AgentLogEntry entry = store.GetJournalEntry(id.Value);
			if (entry == null)
				return;

			string title = "Journal event #" + entry.Id.ToString(CultureInfo.InvariantCulture) +
				(entry.TaskId.HasValue ? " - task #" + entry.TaskId.Value.ToString(CultureInfo.InvariantCulture) : "");
			using (var dialog = new FormAgentLogDetails(title, BuildJournalDetailsText(entry)))
			{
				dialog.ShowDialog(this);
			}
		}

		private void CopyJournalDetailsButton_Click(object sender, EventArgs e)
		{
			if (!SelectedJournalId.HasValue)
				return;

			try
			{
				Clipboard.SetText(journalDetailsBox.Text ?? "");
				toolTip.Show("Copied to clipboard", copyJournalButton, 1500);
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, "Failed to copy text: " + ex.Message, "Agent journal",
					MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		internal void RefreshAgentHeader()
		{
			if (IsDisposed || Disposing)
				return;

			AgentApiConfig cfg = main.CurrentAgentConfig;
			if (cfg == null)
				return;

			syncingHeader = true;
			try
			{
				apiEnabledCheck.Checked = cfg.Enabled;
			}
			finally
			{
				syncingHeader = false;
			}

			if (main.AgentApiRunning)
			{
				apiStatusLabel.Text = "API: running  " + cfg.Endpoint;
				apiStatusLabel.ForeColor = Color.DarkGreen;
				toolTip.SetToolTip(apiStatusLabel, "Agent API is listening on " + cfg.Endpoint);
			}
			else if (!cfg.Enabled)
			{
				apiStatusLabel.Text = "API: disabled";
				apiStatusLabel.ForeColor = Color.Gray;
				toolTip.SetToolTip(apiStatusLabel, "Enable the local HTTP API to accept tasks from an external agent.");
			}
			else
			{
				string error = main.AgentApiError ?? "server is not running";
				apiStatusLabel.Text = "API: error - " + error;
				apiStatusLabel.ForeColor = Color.Firebrick;
				toolTip.SetToolTip(apiStatusLabel, error);
			}

			string storeError = main.AgentLastError;
			if (!string.IsNullOrEmpty(storeError))
			{
				apiStatusLabel.Text = "Queue storage error - " + storeError;
				apiStatusLabel.ForeColor = Color.Firebrick;
				toolTip.SetToolTip(apiStatusLabel, storeError);
			}

			copyInfoButton.Enabled = !string.IsNullOrEmpty(cfg.ApiKey);
			apiSettingsButton.Enabled = true;
		}

		private void UpdateTaskDetails()
		{
			int? id = SelectedTaskId;
			AgentTask task = id.HasValue ? store.GetTask(id.Value) : null;

			if (task == null)
			{
				taskDetailsBox.Text = "Select a task to see its full description and result.";
				cancelTaskButton.Enabled = false;
				requeueTaskButton.Enabled = false;
				deleteTaskButton.Enabled = false;
				return;
			}

			var sb = new StringBuilder();
			sb.Append("Task #").Append(task.Id).Append(" - ").Append(FormatStatus(task.Status));
			sb.AppendLine();
			sb.Append("Created: ").Append(FormatLocalTime(task.CreatedAt, "yyyy-MM-dd HH:mm:ss"));
			if (!string.IsNullOrEmpty(task.ClaimedBy))
				sb.Append(" | Claimed by: ").Append(task.ClaimedBy);
			sb.Append(" | Attempts: ").Append(task.Attempts.ToString(CultureInfo.InvariantCulture));
			sb.AppendLine();
			if (!string.IsNullOrEmpty(task.ClaimedAt))
				sb.Append("Claimed: ").Append(FormatLocalTime(task.ClaimedAt, "yyyy-MM-dd HH:mm:ss"));
			if (!string.IsNullOrEmpty(task.FinishedAt))
				sb.Append(" | Finished: ").Append(FormatLocalTime(task.FinishedAt, "yyyy-MM-dd HH:mm:ss"));
			if (!string.IsNullOrEmpty(task.ClaimedAt) || !string.IsNullOrEmpty(task.FinishedAt))
				sb.AppendLine();
			sb.Append("Area: ").Append(task.Area != null ? task.Area + " (lambda)" : "whole canvas").AppendLine();
			sb.AppendLine("Prompt:");
			sb.AppendLine(task.Prompt ?? "");
			if (!string.IsNullOrEmpty(task.Result))
			{
				sb.AppendLine("Result:");
				sb.AppendLine(task.Result);
			}
			if (!string.IsNullOrEmpty(task.Error))
			{
				sb.AppendLine("Error:");
				sb.AppendLine(task.Error);
			}

			taskDetailsBox.Text = sb.ToString();
			taskDetailsBox.SelectionStart = 0;
			taskDetailsBox.SelectionLength = 0;

			cancelTaskButton.Enabled = task.Status == AgentTaskStatus.Pending || task.Status == AgentTaskStatus.InProgress;
			requeueTaskButton.Enabled = task.Status != AgentTaskStatus.Pending;
			deleteTaskButton.Enabled = task.Status != AgentTaskStatus.InProgress;
		}

		// ------------------------------------------------------------------------------------
		// Header events
		// ------------------------------------------------------------------------------------

		private void ApiEnabledCheck_CheckedChanged(object sender, EventArgs e)
		{
			if (syncingHeader)
				return;

			main.SetAgentApiEnabled(apiEnabledCheck.Checked);
			RefreshAgentHeader();
		}

		private void CopyInfoButton_Click(object sender, EventArgs e)
		{
			try
			{
				Clipboard.SetText(main.GetAgentConnectionInfo());
				MessageBox.Show(this, "Connection info copied to the clipboard. Paste it into your harness prompt or API client.",
					"Agent API", MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, "Failed to copy connection info: " + ex.Message,
					"Agent API", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		// ------------------------------------------------------------------------------------
		// New task and area selection
		// ------------------------------------------------------------------------------------

		private void UpdateAddButton()
		{
			addButton.Enabled = promptBox.Text.Trim().Length > 0;
		}

		private void PromptBox_KeyDown(object sender, KeyEventArgs e)
		{
			if (e.Control && e.KeyCode == Keys.Enter)
			{
				e.SuppressKeyPress = true;
				AddTaskFromUi();
			}
		}

		private void AddTaskFromUi()
		{
			string prompt = promptBox.Text.Trim();
			if (prompt.Length == 0)
				return;

			try
			{
				AgentArea area = pendingArea != null ? pendingArea.Clone() : null;
				AgentTask task = store.AddTask(prompt, area);
				promptBox.Clear();
				pendingArea = null;
				RefreshAreaDisplay();
				SelectTaskRow(task.Id);
				UpdateTaskDetails();
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, "Failed to add task: " + ex.Message, "Agent Queue",
					MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		private void PickAreaButton_Click(object sender, EventArgs e)
		{
			areaLabel.Text = "Drag a rectangle on the Deroute canvas...";
			areaLabel.ForeColor = Color.DarkOrange;
			main.BeginAgentAreaSelection(this);
		}

		internal void SetPickedArea(AgentArea area)
		{
			pendingArea = area != null ? area.Clone() : null;
			RefreshAreaDisplay();

			if (!IsDisposed)
			{
				if (WindowState == FormWindowState.Minimized)
					WindowState = FormWindowState.Normal;
				Activate();
			}
		}

		private void RefreshAreaDisplay()
		{
			if (pendingArea == null)
			{
				areaLabel.Text = "Whole canvas";
				areaLabel.ForeColor = Color.DarkSlateGray;
				clearAreaButton.Enabled = false;
			}
			else
			{
				areaLabel.Text = string.Format(CultureInfo.InvariantCulture,
					"x={0:0.##}, y={1:0.##}, w={2:0.##}, h={3:0.##} (lambda)",
					pendingArea.X, pendingArea.Y, pendingArea.Width, pendingArea.Height);
				areaLabel.ForeColor = Color.DarkGreen;
				clearAreaButton.Enabled = true;
			}
		}

		// ------------------------------------------------------------------------------------
		// Task actions
		// ------------------------------------------------------------------------------------

		private void CancelTaskButton_Click(object sender, EventArgs e)
		{
			int? id = SelectedTaskId;
			if (!id.HasValue)
				return;

			if (MessageBox.Show(this, "Cancel task #" + id.Value + "?", "Agent Queue",
				MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
				return;

			try { store.Cancel(id.Value, "user"); }
			catch (Exception ex) { ShowTaskError(ex); }
		}

		private void RequeueTaskButton_Click(object sender, EventArgs e)
		{
			int? id = SelectedTaskId;
			if (!id.HasValue)
				return;

			if (MessageBox.Show(this, "Return task #" + id.Value + " to the pending queue? Its result/error will be cleared.",
				"Agent Queue", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
				return;

			try { store.Requeue(id.Value, "user", null); }
			catch (Exception ex) { ShowTaskError(ex); }
		}

		private void DeleteTaskButton_Click(object sender, EventArgs e)
		{
			int? id = SelectedTaskId;
			if (!id.HasValue)
				return;

			if (MessageBox.Show(this, "Delete task #" + id.Value + " from the queue? The journal is kept.",
				"Agent Queue", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
				return;

			try { store.Delete(id.Value); }
			catch (Exception ex) { ShowTaskError(ex); }
		}

		private void ShowTaskError(Exception ex)
		{
			MessageBox.Show(this, ex.Message, "Agent Queue", MessageBoxButtons.OK, MessageBoxIcon.Warning);
		}

		private void FormAgentQueue_FormClosed(object sender, FormClosedEventArgs e)
		{
			store.Changed -= Store_Changed;
			main.CancelAgentAreaSelection(this);
			toolTip.Dispose();
		}

		// ------------------------------------------------------------------------------------
		// Formatting helpers
		// ------------------------------------------------------------------------------------

		private static string FirstLine(string text)
		{
			if (string.IsNullOrEmpty(text))
				return "";
			int n = text.IndexOfAny(new[] { '\r', '\n' });
			string first = n >= 0 ? text.Substring(0, n) : text;
			return AgentJson.Shorten(first, 160);
		}

		private static string FormatAreaShort(AgentArea area)
		{
			if (area == null)
				return "whole canvas";
			return string.Format(CultureInfo.InvariantCulture, "x={0:0.#} y={1:0.#} {2:0.#}x{3:0.#}",
				area.X, area.Y, area.Width, area.Height);
		}

		private static string FormatStatus(AgentTaskStatus status)
		{
			switch (status)
			{
				case AgentTaskStatus.Pending: return "Pending";
				case AgentTaskStatus.InProgress: return "In progress";
				case AgentTaskStatus.Completed: return "Completed";
				case AgentTaskStatus.Failed: return "Failed";
				case AgentTaskStatus.Canceled: return "Canceled";
				default: return status.ToString();
			}
		}

		private static string FormatKind(string kind)
		{
			switch (kind)
			{
				case "task.added": return "Task added";
				case "task.claimed": return "Claimed";
				case "task.completed": return "Completed";
				case "task.failed": return "Failed";
				case "task.canceled": return "Canceled";
				case "task.requeued": return "Requeued";
				case "task.deleted": return "Deleted";
				case "agent.message": return "Agent";
				case "entity.create": return "Create";
				case "entity.update": return "Update";
				case "entity.delete": return "Delete";
				case "api.started": return "API started";
				case "api.stopped": return "API stopped";
				case "api.error": return "API error";
				default: return kind ?? "";
			}
		}

		private static string FormatLocalTime(string iso, string format)
		{
			if (string.IsNullOrEmpty(iso))
				return "-";
			DateTime value;
			if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out value))
				return value.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);
			return iso;
		}
	}
}
