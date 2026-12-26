using System;
using System.Collections.Generic;
using System.Globalization;

namespace DerouteSharp.Agent
{
	public enum AgentTaskStatus
	{
		Pending = 0,
		InProgress = 1,
		Completed = 2,
		Failed = 3,
		Canceled = 4,
	}

	/// <summary>
	/// Rectangle (in Lambda coordinates) the task is limited to. Null area means the whole canvas.
	/// </summary>
	public class AgentArea
	{
		public float X { get; set; }
		public float Y { get; set; }
		public float Width { get; set; }
		public float Height { get; set; }

		public AgentArea Clone()
		{
			return new AgentArea { X = X, Y = Y, Width = Width, Height = Height };
		}

		public override string ToString()
		{
			return string.Format(CultureInfo.InvariantCulture, "x={0:0.##}, y={1:0.##}, w={2:0.##}, h={3:0.##}",
				X, Y, Width, Height);
		}
	}

	public class AgentTask
	{
		public int Id { get; set; }
		public string Prompt { get; set; }
		public AgentArea Area { get; set; }
		public AgentTaskStatus Status { get; set; }
		public string ClaimedBy { get; set; }
		public string Result { get; set; }
		public string Error { get; set; }
		public int Attempts { get; set; }
		public string CreatedAt { get; set; }
		public string UpdatedAt { get; set; }
		public string ClaimedAt { get; set; }
		public string FinishedAt { get; set; }

		public AgentTask Clone()
		{
			return new AgentTask
			{
				Id = Id,
				Prompt = Prompt,
				Area = Area != null ? Area.Clone() : null,
				Status = Status,
				ClaimedBy = ClaimedBy,
				Result = Result,
				Error = Error,
				Attempts = Attempts,
				CreatedAt = CreatedAt,
				UpdatedAt = UpdatedAt,
				ClaimedAt = ClaimedAt,
				FinishedAt = FinishedAt,
			};
		}
	}

	public class AgentLogEntry
	{
		public long Id { get; set; }
		public string Timestamp { get; set; }
		public int? TaskId { get; set; }
		public string Agent { get; set; }
		public string Kind { get; set; }
		public string Level { get; set; }
		public string Message { get; set; }

		public AgentLogEntry Clone()
		{
			return new AgentLogEntry
			{
				Id = Id,
				Timestamp = Timestamp,
				TaskId = TaskId,
				Agent = Agent,
				Kind = Kind,
				Level = Level,
				Message = Message,
			};
		}
	}

	public class AgentQueueState
	{
		public int NextTaskId { get; set; }
		public long NextLogId { get; set; }
		public List<AgentTask> Tasks { get; set; }
		public List<AgentLogEntry> Journal { get; set; }
	}

	/// <summary>
	/// Exception which maps directly to an HTTP error response of the agent API.
	/// </summary>
	public class AgentApiException : Exception
	{
		public int StatusCode { get; private set; }

		public AgentApiException(int statusCode, string message) : base(message)
		{
			StatusCode = statusCode;
		}
	}

	public static class AgentTime
	{
		public static string Now()
		{
			return DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
		}
	}

	public static class AgentTaskStatusExtensions
	{
		public static string ToApiName(this AgentTaskStatus status)
		{
			switch (status)
			{
				case AgentTaskStatus.Pending: return "pending";
				case AgentTaskStatus.InProgress: return "in_progress";
				case AgentTaskStatus.Completed: return "completed";
				case AgentTaskStatus.Failed: return "failed";
				case AgentTaskStatus.Canceled: return "canceled";
				default: return status.ToString().ToLowerInvariant();
			}
		}

		public static bool TryParseApiName(string text, out AgentTaskStatus status)
		{
			status = AgentTaskStatus.Pending;
			if (string.IsNullOrWhiteSpace(text))
				return false;

			string normalized = text.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "");
			switch (normalized)
			{
				case "pending":
				case "queued":
				case "waiting":
					status = AgentTaskStatus.Pending;
					return true;
				case "inprogress":
				case "claimed":
				case "running":
					status = AgentTaskStatus.InProgress;
					return true;
				case "completed":
				case "complete":
				case "done":
					status = AgentTaskStatus.Completed;
					return true;
				case "failed":
				case "error":
					status = AgentTaskStatus.Failed;
					return true;
				case "canceled":
				case "cancelled":
					status = AgentTaskStatus.Canceled;
					return true;
				default:
					return false;
			}
		}
	}
}
