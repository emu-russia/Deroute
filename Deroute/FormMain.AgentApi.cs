using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using DerouteSharp.Agent;

namespace DerouteSharp
{
	public partial class FormMain
	{
		private const string AgentApiBasePath = "/api/agent/v1";

		/// <summary>
		/// Called from an AgentHttpServer worker thread. Marshals the request to the UI thread
		/// because all entity modifications must happen there.
		/// </summary>
		private AgentHttpResponse HandleAgentHttpRequest(AgentHttpRequest request)
		{
			try
			{
				if (IsDisposed || Disposing)
					return AgentHttpResponse.Error(503, "Deroute is closing.");

				if (InvokeRequired)
				{
					var function = new Func<AgentHttpRequest, AgentHttpResponse>(HandleAgentHttpRequestOnUi);
					return (AgentHttpResponse)Invoke(function, new object[] { request });
				}

				return HandleAgentHttpRequestOnUi(request);
			}
			catch (ObjectDisposedException)
			{
				return AgentHttpResponse.Error(503, "Deroute is closing.");
			}
			catch (InvalidOperationException)
			{
				return AgentHttpResponse.Error(503, "Deroute is not available.");
			}
			catch (Exception ex)
			{
				return AgentHttpResponse.Error(500, "Internal error: " + ex.Message);
			}
		}

		private AgentHttpResponse HandleAgentHttpRequestOnUi(AgentHttpRequest request)
		{
			if (agentConfig == null)
				return AgentHttpResponse.Error(503, "Agent API is not initialized.");

			string providedKey = AgentExtractApiKey(request);
			if (string.IsNullOrEmpty(providedKey) ||
				string.IsNullOrEmpty(agentConfig.ApiKey) ||
				!AgentConfigStore.FixedTimeEquals(providedKey, agentConfig.ApiKey))
			{
				AgentHttpResponse unauthorized = AgentHttpResponse.Error(401,
					"Unauthorized. Send the API key using 'Authorization: Bearer <API key>' or 'X-Api-Key: <API key>'.");
				unauthorized.Headers["WWW-Authenticate"] = "Bearer";
				return unauthorized;
			}

			AgentSetContextFromRequest(request);
			try
			{
				return AgentRouteRequest(request);
			}
			finally
			{
				agentContextTaskId = null;
				agentContextAgent = null;
			}
		}

		private static string AgentExtractApiKey(AgentHttpRequest request)
		{
			string authorization = request.GetHeader("Authorization");
			if (!string.IsNullOrEmpty(authorization))
			{
				authorization = authorization.Trim();
				if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
					return authorization.Substring(7).Trim();
			}

			string key = request.GetHeader("X-Api-Key");
			return string.IsNullOrEmpty(key) ? null : key.Trim();
		}

		private void AgentSetContextFromRequest(AgentHttpRequest request)
		{
			agentContextTaskId = null;
			agentContextAgent = null;

			int taskId;
			string taskHeader = request.GetHeader("X-Agent-Task");
			if (!string.IsNullOrEmpty(taskHeader) &&
				int.TryParse(taskHeader.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out taskId))
			{
				if (agentStore.GetTask(taskId) != null)
				{
					agentContextTaskId = taskId;
					AgentTask task = agentStore.GetTask(taskId);
					if (task != null)
						agentContextAgent = task.ClaimedBy;
				}
			}

			string agentHeader = request.GetHeader("X-Agent-Name");
			if (!string.IsNullOrWhiteSpace(agentHeader))
			{
				agentHeader = agentHeader.Trim();
				if (agentHeader.Length > 100)
					agentHeader = agentHeader.Substring(0, 100);
				agentContextAgent = agentHeader;
			}

			if (!agentContextTaskId.HasValue)
			{
				List<AgentTask> inProgress = agentStore.GetTasks(AgentTaskStatus.InProgress);
				if (inProgress.Count == 1)
				{
					agentContextTaskId = inProgress[0].Id;
					if (string.IsNullOrEmpty(agentContextAgent))
						agentContextAgent = inProgress[0].ClaimedBy;
				}
			}
		}

		private AgentHttpResponse AgentRouteRequest(AgentHttpRequest request)
		{
			try
			{
				string path = request.Path ?? "/";
				while (path.Length > 1 && path.EndsWith("/"))
					path = path.Substring(0, path.Length - 1);

				if (!path.StartsWith(AgentApiBasePath, StringComparison.OrdinalIgnoreCase))
					return AgentHttpResponse.Error(404, "Unknown endpoint. The Agent API base path is " + AgentApiBasePath + ".");

				string sub = path.Substring(AgentApiBasePath.Length);
				string method = (request.Method ?? "GET").ToUpperInvariant();

				if (sub.Length == 0 || sub == "/")
				{
					if (method == "GET")
						return AgentServiceInfoResponse();
					return AgentMethodNotAllowed("GET");
				}

				string[] segments = sub.Trim('/').Split('/');
				switch (segments[0].ToLowerInvariant())
				{
					case "ping":
						if (segments.Length != 1)
							return AgentHttpResponse.Error(404, "Unknown endpoint.");
						if (method != "GET")
							return AgentMethodNotAllowed("GET");
						return AgentHttpResponse.Json(200, new Dictionary<string, object>
						{
							{ "ok", true },
							{ "service", "Deroute Agent Queue" },
							{ "apiVersion", 1 },
							{ "time", AgentTime.Now() },
							{ "taskCounts", agentStore.GetCounts() },
						});

					case "tasks":
					case "queue":
						return AgentRouteTasks(request, method, segments);

					case "journal":
						return AgentRouteJournal(request, method, segments);

					case "context":
					case "canvas":
						return AgentRouteContext(request, method, segments);

					case "entities":
						return AgentRouteEntities(request, method, segments);

					case "selection":
						return AgentRouteSelection(request, method, segments);

					default:
						return AgentHttpResponse.Error(404, "Unknown endpoint. Use GET " + AgentApiBasePath + " to list available endpoints.");
				}
			}
			catch (AgentApiException ex)
			{
				return AgentHttpResponse.Error(ex.StatusCode, ex.Message);
			}
			catch (Exception ex)
			{
				return AgentHttpResponse.Error(500, "Internal error: " + ex.Message);
			}
		}

		private static AgentHttpResponse AgentMethodNotAllowed(string allow)
		{
			AgentHttpResponse response = AgentHttpResponse.Error(405, "Method not allowed for this endpoint.");
			response.Headers["Allow"] = allow;
			return response;
		}

		private AgentHttpResponse AgentServiceInfoResponse()
		{
			var info = new Dictionary<string, object>
			{
				{ "ok", true },
				{ "service", "Deroute Agent Queue" },
				{ "apiVersion", 1 },
				{ "authentication", "Send 'Authorization: Bearer <API key>' or 'X-Api-Key: <API key>' with every request." },
				{ "attribution", "Optional headers 'X-Agent-Name: <name>' and 'X-Agent-Task: <task id>' attach entity edits to a task in the journal." },
				{ "taskCounts", agentStore.GetCounts() },
				{ "endpoints", new[]
					{
						"GET    /ping",
						"GET    /tasks?status=pending",
						"POST   /tasks/claim                         body: {\"agent\":\"name\"} (optional taskId)",
						"GET    /tasks/{id}",
						"POST   /tasks/{id}/claim",
						"POST   /tasks/{id}/log                      body: {\"message\":\"...\",\"level\":\"info\"}",
						"POST   /tasks/{id}/complete                 body: {\"result\":\"...\"}",
						"POST   /tasks/{id}/fail                     body: {\"error\":\"...\"}",
						"POST   /tasks/{id}/release                  body: {\"reason\":\"...\"}",
						"GET    /journal?after={id}&taskId={id}&limit=100",
						"GET    /context",
						"GET    /canvas/image?taskId={id}&maxSize=1600   (or x,y,width,height,padding in image pixels)",
						"GET    /entities",
						"GET    /entities/{id}",
						"POST   /entities                            create entity",
						"PATCH  /entities/{id}                       update entity fields",
						"DELETE /entities/{id}",
						"GET    /selection",
						"POST   /selection                           body: {\"ids\":[\"e1\",\"e2\"],\"mode\":\"replace|add|remove|clear\"}",
					} },
			};
			return AgentHttpResponse.Json(200, info);
		}

		// ------------------------------------------------------------------------------------
		// Tasks and journal
		// ------------------------------------------------------------------------------------

		private static int AgentParseTaskId(string text)
		{
			int id;
			if (string.IsNullOrWhiteSpace(text) || !int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out id) || id <= 0)
				throw new AgentApiException(404, "Task '" + text + "' was not found.");
			return id;
		}

		private static Dictionary<string, object> AgentTaskToApi(AgentTask task)
		{
			Dictionary<string, object> area = null;
			if (task.Area != null)
			{
				area = new Dictionary<string, object>
				{
					{ "x", task.Area.X },
					{ "y", task.Area.Y },
					{ "width", task.Area.Width },
					{ "height", task.Area.Height },
				};
			}

			return new Dictionary<string, object>
			{
				{ "id", task.Id },
				{ "prompt", task.Prompt },
				{ "area", area },
				{ "status", task.Status.ToApiName() },
				{ "claimedBy", task.ClaimedBy },
				{ "result", task.Result },
				{ "error", task.Error },
				{ "attempts", task.Attempts },
				{ "createdAt", task.CreatedAt },
				{ "updatedAt", task.UpdatedAt },
				{ "claimedAt", task.ClaimedAt },
				{ "finishedAt", task.FinishedAt },
			};
		}

		private static Dictionary<string, object> AgentJournalToApi(AgentLogEntry entry)
		{
			return new Dictionary<string, object>
			{
				{ "id", entry.Id },
				{ "timestamp", entry.Timestamp },
				{ "taskId", entry.TaskId },
				{ "agent", entry.Agent },
				{ "kind", entry.Kind },
				{ "level", entry.Level },
				{ "message", entry.Message },
			};
		}

		private AgentHttpResponse AgentRouteTasks(AgentHttpRequest request, string method, string[] segments)
		{
			string route = segments[0].ToLowerInvariant();

			if (segments.Length == 1)
			{
				if (method != "GET")
					return AgentMethodNotAllowed("GET");

				List<AgentTask> tasks;
				string statusText = request.GetQuery("status");
				if (!string.IsNullOrWhiteSpace(statusText) && !string.Equals(statusText.Trim(), "all", StringComparison.OrdinalIgnoreCase))
				{
					AgentTaskStatus status;
					if (!AgentTaskStatusExtensions.TryParseApiName(statusText, out status))
						throw new AgentApiException(400, "Unknown status '" + statusText + "'. Valid values: pending, in_progress, completed, failed, canceled, all.");
					tasks = agentStore.GetTasks(status);
				}
				else
				{
					tasks = agentStore.GetTasks();
				}

				string limitText = request.GetQuery("limit");
				if (!string.IsNullOrEmpty(limitText))
				{
					int limit;
					if (!int.TryParse(limitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) || limit < 1 || limit > 1000)
						throw new AgentApiException(400, "Parameter 'limit' must be an integer in range 1..1000.");
					if (tasks.Count > limit)
						tasks = tasks.Take(limit).ToList();
				}

				var list = new List<Dictionary<string, object>>();
				foreach (AgentTask task in tasks)
					list.Add(AgentTaskToApi(task));

				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "counts", agentStore.GetCounts() },
					{ "count", list.Count },
					{ "tasks", list },
				});
			}

			if (segments.Length == 2 && string.Equals(segments[1], "claim", StringComparison.OrdinalIgnoreCase))
			{
				if (method != "POST")
					return AgentMethodNotAllowed("POST");

				Dictionary<string, object> body = AgentReadOptionalBody(request);
				string agent = AgentBodyAgentName(body, request) ?? "agent";

				int? requestedTaskId = null;
				object rawTaskId;
				if (AgentJson.TryGet(body, "taskId", out rawTaskId) && rawTaskId != null)
				{
					if (rawTaskId is string)
					{
						int parsed;
						if (!int.TryParse((string)rawTaskId, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
							throw new AgentApiException(400, "Field 'taskId' must be an integer.");
						requestedTaskId = parsed;
					}
					else
					{
						requestedTaskId = AgentIntValue(rawTaskId, "taskId");
					}
				}

				AgentTask claimed = agentStore.Claim(requestedTaskId, agent);
				if (claimed == null)
				{
					return AgentHttpResponse.Json(404, new Dictionary<string, object>
					{
						{ "ok", false },
						{ "error", "No pending tasks in the queue." },
						{ "counts", agentStore.GetCounts() },
					});
				}

				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "task", AgentTaskToApi(claimed) },
				});
			}

			int taskId = AgentParseTaskId(segments[1]);

			if (segments.Length == 2)
			{
				if (method != "GET")
					return AgentMethodNotAllowed("GET");

				AgentTask task = agentStore.GetTask(taskId);
				if (task == null)
					throw new AgentApiException(404, "Task #" + taskId + " was not found.");

				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "task", AgentTaskToApi(task) },
				});
			}

			if (segments.Length != 3)
				throw new AgentApiException(404, "Unknown task endpoint.");

			string action = segments[2].ToLowerInvariant();

			if (action == "claim")
			{
				if (method != "POST")
					return AgentMethodNotAllowed("POST");

				Dictionary<string, object> body = AgentReadOptionalBody(request);
				string agent = AgentBodyAgentName(body, request) ?? "agent";
				AgentTask claimed = agentStore.Claim(taskId, agent);
				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "task", AgentTaskToApi(claimed) },
				});
			}

			if (method != "POST")
				return AgentMethodNotAllowed("POST");

			if (action == "log")
			{
				Dictionary<string, object> body = AgentReadRequiredBody(request);
				object rawMessage;
				if (!AgentJson.TryGet(body, "message", out rawMessage))
					throw new AgentApiException(400, "Field 'message' is required.");
				string message = AgentStringValue(rawMessage, "message");
				if (string.IsNullOrWhiteSpace(message))
					throw new AgentApiException(400, "Field 'message' must not be empty.");

				string level = "info";
				object rawLevel;
				if (AgentJson.TryGet(body, "level", out rawLevel) && rawLevel != null)
				{
					level = (AgentStringValue(rawLevel, "level") ?? "info").Trim().ToLowerInvariant();
					if (level.Length == 0)
						level = "info";
					if (level.Length > 30)
						level = level.Substring(0, 30);
				}

				string agent = AgentBodyAgentName(body, request);
				if (string.IsNullOrWhiteSpace(agent))
					agent = agentContextAgent;
				if (string.IsNullOrWhiteSpace(agent))
				{
					AgentTask logTask = agentStore.GetTask(taskId);
					if (logTask != null)
						agent = logTask.ClaimedBy;
				}
				if (string.IsNullOrWhiteSpace(agent))
					agent = "agent";
				AgentLogEntry entry = agentStore.AddJournal(taskId, agent, "agent.message", level, message);
				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "entry", AgentJournalToApi(entry) },
				});
			}

			if (action == "complete")
			{
				Dictionary<string, object> body = AgentReadOptionalBody(request);
				string result = "";
				object rawResult;
				if (AgentJson.TryGet(body, "result", out rawResult) && rawResult != null)
					result = AgentStringValue(rawResult, "result") ?? "";
				string agent = AgentBodyAgentName(body, request);
				AgentTask completed = agentStore.Complete(taskId, result, agent);
				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "task", AgentTaskToApi(completed) },
				});
			}

			if (action == "fail")
			{
				Dictionary<string, object> body = AgentReadRequiredBody(request);
				object rawError;
				if (!AgentJson.TryGet(body, "error", out rawError))
					throw new AgentApiException(400, "Field 'error' is required.");
				string error = AgentStringValue(rawError, "error");
				if (string.IsNullOrWhiteSpace(error))
					throw new AgentApiException(400, "Field 'error' must not be empty.");
				string agent = AgentBodyAgentName(body, request);
				AgentTask failed = agentStore.Fail(taskId, error, agent);
				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "task", AgentTaskToApi(failed) },
				});
			}

			if (action == "release")
			{
				Dictionary<string, object> body = AgentReadOptionalBody(request);
				string reason = null;
				object rawReason;
				if (AgentJson.TryGet(body, "reason", out rawReason) && rawReason != null)
					reason = AgentStringValue(rawReason, "reason");
				string agent = AgentBodyAgentName(body, request);
				if (string.IsNullOrWhiteSpace(agent))
				{
					AgentTask releaseTask = agentStore.GetTask(taskId);
					if (releaseTask != null)
						agent = releaseTask.ClaimedBy;
				}
				if (string.IsNullOrWhiteSpace(agent))
					agent = "agent";
				AgentTask released = agentStore.Requeue(taskId, agent, reason);
				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "task", AgentTaskToApi(released) },
				});
			}

			throw new AgentApiException(404, "Unknown task action '" + action + "'.");
		}

		private static Dictionary<string, object> AgentReadOptionalBody(AgentHttpRequest request)
		{
			if (string.IsNullOrWhiteSpace(request.BodyText))
				return new Dictionary<string, object>();
			return AgentJson.ParseObject(request.BodyText);
		}

		private static Dictionary<string, object> AgentReadRequiredBody(AgentHttpRequest request)
		{
			if (string.IsNullOrWhiteSpace(request.BodyText))
				throw new AgentApiException(400, "JSON request body is required.");
			return AgentJson.ParseObject(request.BodyText);
		}

		private static string AgentBodyAgentName(Dictionary<string, object> body, AgentHttpRequest request)
		{
			string agent = null;
			object raw;
			if (AgentJson.TryGet(body, "agent", out raw) && raw != null)
				agent = AgentStringValue(raw, "agent");
			if (string.IsNullOrWhiteSpace(agent))
				agent = request.GetHeader("X-Agent-Name");
			return string.IsNullOrWhiteSpace(agent) ? null : agent.Trim();
		}

		private AgentHttpResponse AgentRouteJournal(AgentHttpRequest request, string method, string[] segments)
		{
			if (segments.Length != 1)
				throw new AgentApiException(404, "Unknown journal endpoint.");
			if (method != "GET")
				return AgentMethodNotAllowed("GET");

			long after = 0;
			string afterText = request.GetQuery("after");
			if (!string.IsNullOrEmpty(afterText) && !long.TryParse(afterText, NumberStyles.Integer, CultureInfo.InvariantCulture, out after))
				throw new AgentApiException(400, "Parameter 'after' must be an integer journal entry id.");
			if (after < 0)
				throw new AgentApiException(400, "Parameter 'after' must not be negative.");

			int? taskId = null;
			string taskText = request.GetQuery("taskId");
			if (!string.IsNullOrEmpty(taskText))
			{
				int parsed;
				if (!int.TryParse(taskText, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) || parsed <= 0)
					throw new AgentApiException(400, "Parameter 'taskId' must be a positive integer.");
				taskId = parsed;
			}

			int limit = 100;
			string limitText = request.GetQuery("limit");
			if (!string.IsNullOrEmpty(limitText) && (!int.TryParse(limitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) || limit < 1 || limit > 1000))
				throw new AgentApiException(400, "Parameter 'limit' must be an integer in range 1..1000.");

			List<AgentLogEntry> entries = agentStore.GetJournal(after, taskId, limit);
			var list = new List<Dictionary<string, object>>();
			foreach (AgentLogEntry entry in entries)
				list.Add(AgentJournalToApi(entry));

			long lastId = list.Count > 0 ? entries[entries.Count - 1].Id : after;
			return AgentHttpResponse.Json(200, new Dictionary<string, object>
			{
				{ "ok", true },
				{ "entries", list },
				{ "count", list.Count },
				{ "lastId", lastId },
			});
		}

		private AgentHttpResponse AgentRouteContext(AgentHttpRequest request, string method, string[] segments)
		{
			if (method != "GET")
				return AgentMethodNotAllowed("GET");

			if (string.Equals(segments[0], "canvas", StringComparison.OrdinalIgnoreCase))
			{
				if (segments.Length == 2 && string.Equals(segments[1], "image", StringComparison.OrdinalIgnoreCase))
					return AgentGetImageResponse(request.Query);

				if (segments.Length != 1)
					throw new AgentApiException(404, "Unknown canvas endpoint.");
			}
			else if (segments.Length != 1)
			{
				throw new AgentApiException(404, "Unknown context endpoint.");
			}

			Dictionary<string, object> payload = AgentGetContext();
			payload["ok"] = true;
			return AgentHttpResponse.Json(200, payload);
		}

		// ------------------------------------------------------------------------------------
		// Entities and selection
		// ------------------------------------------------------------------------------------

		private AgentHttpResponse AgentRouteEntities(AgentHttpRequest request, string method, string[] segments)
		{
			if (segments.Length == 1)
			{
				if (method == "GET")
				{
					List<Dictionary<string, object>> entities = AgentListEntities();
					string typeFilter = request.GetQuery("type");
					if (!string.IsNullOrWhiteSpace(typeFilter))
					{
						EntityType filterType = AgentParseEntityType(typeFilter);
						entities = entities.Where(e => string.Equals((string)e["type"], filterType.ToString(), StringComparison.OrdinalIgnoreCase)).ToList();
					}

					return AgentHttpResponse.Json(200, new Dictionary<string, object>
					{
						{ "ok", true },
						{ "count", entities.Count },
						{ "entities", entities },
					});
				}

				if (method == "POST")
				{
					Dictionary<string, object> body = AgentReadRequiredBody(request);
					Dictionary<string, object> entity = AgentCreateEntity(body);
					return AgentHttpResponse.Json(201, new Dictionary<string, object>
					{
						{ "ok", true },
						{ "entity", entity },
					});
				}

				return AgentMethodNotAllowed("GET, POST");
			}

			if (segments.Length != 2)
				throw new AgentApiException(404, "Unknown entity endpoint. Use /entities or /entities/{id}.");

			string id = segments[1];

			if (method == "GET")
			{
				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "entity", AgentGetEntity(id) },
				});
			}

			if (method == "PATCH" || method == "PUT" || method == "POST")
			{
				Dictionary<string, object> body = AgentReadRequiredBody(request);
				Dictionary<string, object> entity = AgentUpdateEntity(id, body);
				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "entity", entity },
				});
			}

			if (method == "DELETE")
			{
				Dictionary<string, object> result = AgentDeleteEntity(id);
				result["ok"] = true;
				return AgentHttpResponse.Json(200, result);
			}

			return AgentMethodNotAllowed("GET, PATCH, PUT, DELETE");
		}

		private AgentHttpResponse AgentRouteSelection(AgentHttpRequest request, string method, string[] segments)
		{
			if (segments.Length != 1)
				throw new AgentApiException(404, "Unknown selection endpoint.");

			if (method == "GET")
			{
				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "selectedIds", AgentGetSelectedIds() },
				});
			}

			if (method == "POST")
			{
				Dictionary<string, object> body = AgentReadRequiredBody(request);
				List<string> selected = AgentSetSelection(body);
				return AgentHttpResponse.Json(200, new Dictionary<string, object>
				{
					{ "ok", true },
					{ "selectedIds", selected },
				});
			}

			return AgentMethodNotAllowed("GET, POST");
		}
	}
}
