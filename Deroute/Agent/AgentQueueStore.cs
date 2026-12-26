using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DerouteSharp.Agent
{
	/// <summary>
	/// Persistent task queue and agent journal. All methods are expected to be called on the UI thread.
	/// </summary>
	public class AgentQueueStore
	{
		private readonly object sync = new object();
		private readonly string storagePath;
		private AgentQueueState state = new AgentQueueState();

		public event EventHandler Changed;

		public string LastError { get; private set; }

		public AgentQueueStore(string storagePath)
		{
			this.storagePath = storagePath;
			Load();
		}

		private void Load()
		{
			try
			{
				if (!File.Exists(storagePath))
				{
					state = NewState();
					return;
				}

				string json = File.ReadAllText(storagePath, Encoding.UTF8);
				AgentQueueState loaded = AgentJson.Deserialize<AgentQueueState>(json);
				if (loaded == null)
					loaded = NewState();

				if (loaded.Tasks == null)
					loaded.Tasks = new List<AgentTask>();
				if (loaded.Journal == null)
					loaded.Journal = new List<AgentLogEntry>();

				int maxTaskId = loaded.Tasks.Count == 0 ? 0 : loaded.Tasks.Max(t => t.Id);
				long maxLogId = loaded.Journal.Count == 0 ? 0 : loaded.Journal.Max(l => l.Id);
				if (loaded.NextTaskId <= maxTaskId)
					loaded.NextTaskId = maxTaskId + 1;
				if (loaded.NextTaskId < 1)
					loaded.NextTaskId = 1;
				if (loaded.NextLogId <= maxLogId)
					loaded.NextLogId = maxLogId + 1;
				if (loaded.NextLogId < 1)
					loaded.NextLogId = 1;

				state = loaded;

				// An agent cannot continue a task after the application has been restarted.
				// Return interrupted work to the queue so it can be handled again.
				bool changed = false;
				foreach (AgentTask task in state.Tasks)
				{
					if (task.Status == AgentTaskStatus.InProgress)
					{
						task.Status = AgentTaskStatus.Pending;
						task.ClaimedBy = null;
						task.ClaimedAt = null;
						task.FinishedAt = null;
						task.UpdatedAt = AgentTime.Now();
						AddLogLocked(task.Id, null, "task.requeued", "warning",
							"Task #" + task.Id + " returned to the queue after application restart.");
						changed = true;
					}
				}

				if (changed)
					TrySaveLocked();
			}
			catch (Exception ex)
			{
				LastError = "Failed to load the agent queue: " + ex.Message;
				TryBackupBrokenFile();
				state = NewState();
			}
		}

		private static AgentQueueState NewState()
		{
			return new AgentQueueState
			{
				NextTaskId = 1,
				NextLogId = 1,
				Tasks = new List<AgentTask>(),
				Journal = new List<AgentLogEntry>(),
			};
		}

		private void TryBackupBrokenFile()
		{
			try
			{
				if (File.Exists(storagePath))
				{
					string backup = storagePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
					File.Copy(storagePath, backup, true);
				}
			}
			catch
			{
			}
		}

		private void TrySaveLocked()
		{
			try
			{
				SaveLocked();
				LastError = null;
			}
			catch (Exception ex)
			{
				LastError = "Failed to save the agent queue: " + ex.Message;
			}
		}

		private void SaveLocked()
		{
			Directory.CreateDirectory(Path.GetDirectoryName(storagePath));
			string json = AgentJson.Serialize(state);
			string temp = storagePath + ".tmp";
			File.WriteAllText(temp, json, new UTF8Encoding(false));

			if (File.Exists(storagePath))
			{
				try
				{
					File.Replace(temp, storagePath, null);
				}
				catch
				{
					File.Copy(temp, storagePath, true);
					File.Delete(temp);
				}
			}
			else
			{
				File.Move(temp, storagePath);
			}
		}

		/// <summary>
		/// Explicit save. Normally every mutation saves the state automatically.
		/// </summary>
		public void Save()
		{
			lock (sync)
			{
				TrySaveLocked();
			}
		}

		private void NotifyChanged()
		{
			EventHandler handler = Changed;
			if (handler != null)
				handler(this, EventArgs.Empty);
		}

		private string AddLogLocked(int? taskId, string agent, string kind, string level, string message)
		{
			var entry = new AgentLogEntry
			{
				Id = state.NextLogId++,
				Timestamp = AgentTime.Now(),
				TaskId = taskId,
				Agent = string.IsNullOrWhiteSpace(agent) ? null : agent.Trim(),
				Kind = kind,
				Level = string.IsNullOrWhiteSpace(level) ? "info" : level,
				Message = message ?? "",
			};
			state.Journal.Add(entry);
			return entry.Timestamp;
		}

		private static string NormalizeAgentName(string agent)
		{
			string name = (agent ?? "").Trim();
			if (name.Length == 0)
				name = "agent";
			if (name.Length > 100)
				name = name.Substring(0, 100);
			return name;
		}

		public List<AgentTask> GetTasks()
		{
			lock (sync)
			{
				return state.Tasks.OrderBy(t => t.Id).Select(t => t.Clone()).ToList();
			}
		}

		public List<AgentTask> GetTasks(AgentTaskStatus status)
		{
			lock (sync)
			{
				return state.Tasks.Where(t => t.Status == status).OrderBy(t => t.Id).Select(t => t.Clone()).ToList();
			}
		}

		public AgentTask GetTask(int id)
		{
			lock (sync)
			{
				AgentTask task = state.Tasks.FirstOrDefault(t => t.Id == id);
				return task != null ? task.Clone() : null;
			}
		}

		public Dictionary<string, int> GetCounts()
		{
			lock (sync)
			{
				return new Dictionary<string, int>
				{
					{ "pending", state.Tasks.Count(t => t.Status == AgentTaskStatus.Pending) },
					{ "inProgress", state.Tasks.Count(t => t.Status == AgentTaskStatus.InProgress) },
					{ "completed", state.Tasks.Count(t => t.Status == AgentTaskStatus.Completed) },
					{ "failed", state.Tasks.Count(t => t.Status == AgentTaskStatus.Failed) },
					{ "canceled", state.Tasks.Count(t => t.Status == AgentTaskStatus.Canceled) },
					{ "total", state.Tasks.Count },
				};
			}
		}

		public List<AgentLogEntry> GetJournal()
		{
			lock (sync)
			{
				return state.Journal.Select(l => l.Clone()).ToList();
			}
		}

		public AgentLogEntry GetJournalEntry(long id)
		{
			lock (sync)
			{
				AgentLogEntry entry = state.Journal.FirstOrDefault(l => l.Id == id);
				return entry != null ? entry.Clone() : null;
			}
		}

		public List<AgentLogEntry> GetJournal(long afterId, int? taskId, int limit)
		{
			lock (sync)
			{
				IEnumerable<AgentLogEntry> query = state.Journal.Where(l => l.Id > afterId);
				if (taskId.HasValue)
					query = query.Where(l => l.TaskId == taskId.Value);
				if (limit <= 0)
					limit = 100;
				return query.OrderBy(l => l.Id).Take(limit).Select(l => l.Clone()).ToList();
			}
		}

		public AgentLogEntry AddJournal(int? taskId, string agent, string kind, string level, string message)
		{
			if (string.IsNullOrWhiteSpace(message))
				throw new AgentApiException(400, "Field 'message' must not be empty.");

			AgentLogEntry result;
			lock (sync)
			{
				if (taskId.HasValue && !state.Tasks.Any(t => t.Id == taskId.Value))
					throw new AgentApiException(404, "Task #" + taskId.Value + " was not found.");

				AddLogLocked(taskId, agent, kind, level, message);
				TrySaveLocked();
				result = state.Journal[state.Journal.Count - 1].Clone();
			}

			NotifyChanged();
			return result;
		}

		public AgentTask AddTask(string prompt, AgentArea area)
		{
			string text = (prompt ?? "").Trim();
			if (text.Length == 0)
				throw new AgentApiException(400, "Task prompt must not be empty.");

			AgentTask task;
			lock (sync)
			{
				string now = AgentTime.Now();
				task = new AgentTask
				{
					Id = state.NextTaskId++,
					Prompt = text,
					Area = area != null ? area.Clone() : null,
					Status = AgentTaskStatus.Pending,
					Attempts = 0,
					CreatedAt = now,
					UpdatedAt = now,
				};
				state.Tasks.Add(task);
				AddLogLocked(task.Id, null, "task.added", "info",
					"New task #" + task.Id + ": " + AgentJson.Shorten(text, 180) +
					(task.Area != null ? " [area: " + task.Area + "]" : " [whole canvas]"));
				TrySaveLocked();
				task = task.Clone();
			}

			NotifyChanged();
			return task;
		}

		/// <summary>
		/// Claims a pending task. If taskId is null the oldest pending task is claimed.
		/// Returns null when no pending task exists (only for the "next task" mode).
		/// </summary>
		public AgentTask Claim(int? taskId, string agent)
		{
			AgentTask result;
			lock (sync)
			{
				AgentTask task;
				if (taskId.HasValue)
				{
					task = state.Tasks.FirstOrDefault(t => t.Id == taskId.Value);
					if (task == null)
						throw new AgentApiException(404, "Task #" + taskId.Value + " was not found.");
					if (task.Status != AgentTaskStatus.Pending)
						throw new AgentApiException(409, "Task #" + task.Id + " is " + task.Status.ToApiName() +
							" and cannot be claimed. Only pending tasks can be claimed.");
				}
				else
				{
					task = state.Tasks.Where(t => t.Status == AgentTaskStatus.Pending).OrderBy(t => t.Id).FirstOrDefault();
					if (task == null)
						return null;
				}

				string actor = NormalizeAgentName(agent);
				string now = AgentTime.Now();
				task.Status = AgentTaskStatus.InProgress;
				task.ClaimedBy = actor;
				task.ClaimedAt = now;
				task.UpdatedAt = now;
				task.FinishedAt = null;
				task.Result = null;
				task.Error = null;
				task.Attempts++;

				AddLogLocked(task.Id, actor, "task.claimed", "info",
					"Task #" + task.Id + " claimed by " + actor + ".");
				TrySaveLocked();
				result = task.Clone();
			}

			NotifyChanged();
			return result;
		}

		public AgentTask Complete(int taskId, string result, string agent)
		{
			AgentTask output;
			lock (sync)
			{
				AgentTask task = RequireTaskLocked(taskId);
				if (task.Status != AgentTaskStatus.InProgress)
					throw new AgentApiException(409, "Task #" + taskId + " is " + task.Status.ToApiName() +
						". Only an in_progress task can be completed.");

				string actor = string.IsNullOrWhiteSpace(agent) ? task.ClaimedBy : NormalizeAgentName(agent);
				string now = AgentTime.Now();
				task.Status = AgentTaskStatus.Completed;
				task.Result = result ?? "";
				task.Error = null;
				task.FinishedAt = now;
				task.UpdatedAt = now;

				string text = "Task #" + task.Id + " completed.";
				if (!string.IsNullOrWhiteSpace(task.Result))
					text += Environment.NewLine + task.Result;
				AddLogLocked(task.Id, actor, "task.completed", "info", text);
				TrySaveLocked();
				output = task.Clone();
			}

			NotifyChanged();
			return output;
		}

		public AgentTask Fail(int taskId, string error, string agent)
		{
			if (string.IsNullOrWhiteSpace(error))
				throw new AgentApiException(400, "Field 'error' must not be empty.");

			AgentTask output;
			lock (sync)
			{
				AgentTask task = RequireTaskLocked(taskId);
				if (task.Status != AgentTaskStatus.InProgress)
					throw new AgentApiException(409, "Task #" + taskId + " is " + task.Status.ToApiName() +
						". Only an in_progress task can be failed.");

				string actor = string.IsNullOrWhiteSpace(agent) ? task.ClaimedBy : NormalizeAgentName(agent);
				string now = AgentTime.Now();
				task.Status = AgentTaskStatus.Failed;
				task.Error = error;
				task.Result = null;
				task.FinishedAt = now;
				task.UpdatedAt = now;

				AddLogLocked(task.Id, actor, "task.failed", "error",
					"Task #" + task.Id + " failed: " + error);
				TrySaveLocked();
				output = task.Clone();
			}

			NotifyChanged();
			return output;
		}

		/// <summary>
		/// Returns a task to the pending queue (used by the UI and by an agent releasing its claim).
		/// </summary>
		public AgentTask Requeue(int taskId, string actor, string reason)
		{
			AgentTask output;
			lock (sync)
			{
				AgentTask task = RequireTaskLocked(taskId);
				if (task.Status == AgentTaskStatus.Pending)
					throw new AgentApiException(409, "Task #" + taskId + " is already pending.");

				string who = string.IsNullOrWhiteSpace(actor) ? "user" : actor.Trim();
				task.Status = AgentTaskStatus.Pending;
				task.ClaimedBy = null;
				task.ClaimedAt = null;
				task.FinishedAt = null;
				task.Result = null;
				task.Error = null;
				task.UpdatedAt = AgentTime.Now();

				string text = "Task #" + task.Id + " returned to the queue by " + who + ".";
				if (!string.IsNullOrWhiteSpace(reason))
					text += " " + AgentJson.Shorten(reason, 400);
				AddLogLocked(task.Id, who, "task.requeued", "warning", text);
				TrySaveLocked();
				output = task.Clone();
			}

			NotifyChanged();
			return output;
		}

		public AgentTask Cancel(int taskId, string actor)
		{
			AgentTask output;
			lock (sync)
			{
				AgentTask task = RequireTaskLocked(taskId);
				if (task.Status != AgentTaskStatus.Pending && task.Status != AgentTaskStatus.InProgress)
					throw new AgentApiException(409, "Task #" + taskId + " is " + task.Status.ToApiName() +
						" and cannot be canceled.");

				string who = string.IsNullOrWhiteSpace(actor) ? "user" : actor.Trim();
				string now = AgentTime.Now();
				task.Status = AgentTaskStatus.Canceled;
				task.FinishedAt = now;
				task.UpdatedAt = now;
				AddLogLocked(task.Id, who, "task.canceled", "warning", "Task #" + task.Id + " canceled by " + who + ".");
				TrySaveLocked();
				output = task.Clone();
			}

			NotifyChanged();
			return output;
		}

		public void Delete(int taskId)
		{
			lock (sync)
			{
				AgentTask task = RequireTaskLocked(taskId);
				if (task.Status == AgentTaskStatus.InProgress)
					throw new AgentApiException(409, "Task #" + taskId + " is in progress. Cancel or return it to the queue first.");

				state.Tasks.Remove(task);
				AddLogLocked(task.Id, null, "task.deleted", "info", "Task #" + task.Id + " deleted.");
				TrySaveLocked();
			}

			NotifyChanged();
		}

		private AgentTask RequireTaskLocked(int taskId)
		{
			AgentTask task = state.Tasks.FirstOrDefault(t => t.Id == taskId);
			if (task == null)
				throw new AgentApiException(404, "Task #" + taskId + " was not found.");
			return task;
		}
	}
}
