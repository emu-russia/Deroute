using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using DerouteSharp.Agent;

namespace DerouteSharp
{
	public partial class FormMain
	{
		private AgentQueueStore agentStore;
		private AgentApiConfig agentConfig;
		private AgentHttpServer agentServer;
		private string agentServerError;
		private FormAgentQueue agentQueueForm;
		private FormAgentQueue agentAreaPicker;

		private readonly Dictionary<Entity, string> agentEntityToId = new Dictionary<Entity, string>();
		private readonly Dictionary<string, Entity> agentIdToEntity = new Dictionary<string, Entity>(StringComparer.OrdinalIgnoreCase);
		private int agentNextEntityId = 1;

		private int? agentContextTaskId;
		private string agentContextAgent;

		internal AgentQueueStore AgentStore
		{
			get { return agentStore; }
		}

		internal AgentApiConfig CurrentAgentConfig
		{
			get { return agentConfig != null ? agentConfig.Clone() : null; }
		}

		internal bool AgentApiRunning
		{
			get { return agentServer != null && agentServer.IsRunning; }
		}

		internal string AgentApiError
		{
			get { return agentServerError; }
		}

		internal string AgentLastError
		{
			get { return agentStore != null ? agentStore.LastError : null; }
		}

		private void InitializeAgentFeature()
		{
			agentConfig = AgentConfigStore.Load();
			agentStore = new AgentQueueStore(AgentPaths.QueueFile);

			BuildAgentMenu();
			this.FormClosing += AgentFeature_FormClosing;

			if (agentConfig.Enabled)
				StartAgentServer();
		}

		private void AgentFeature_FormClosing(object sender, FormClosingEventArgs e)
		{
			ShutdownAgentFeature();
		}

		private void ShutdownAgentFeature()
		{
			StopAgentServer();

			if (agentQueueForm != null && !agentQueueForm.IsDisposed)
			{
				try { agentQueueForm.Close(); }
				catch { }
			}
			agentQueueForm = null;
			agentAreaPicker = null;

			if (agentStore != null)
			{
				try { agentStore.Save(); }
				catch { }
			}
		}

		private void BuildAgentMenu()
		{
			var agentsMenu = new ToolStripMenuItem("Agents");

			var queueItem = new ToolStripMenuItem("Task queue && journal...");
			queueItem.Click += delegate { ShowAgentQueue(); };
			agentsMenu.DropDownItems.Add(queueItem);

			var settingsItem = new ToolStripMenuItem("Agent API settings...");
			settingsItem.Click += delegate { ShowAgentApiSettings(this); };
			agentsMenu.DropDownItems.Add(settingsItem);

			agentsMenu.DropDownItems.Add(new ToolStripSeparator());

			var copyItem = new ToolStripMenuItem("Copy connection info");
			copyItem.Click += delegate { CopyAgentConnectionInfoToClipboard(); };
			agentsMenu.DropDownItems.Add(copyItem);

			int helpIndex = menuStrip1.Items.IndexOf(helpToolStripMenuItem);
			if (helpIndex >= 0)
				menuStrip1.Items.Insert(helpIndex, agentsMenu);
			else
				menuStrip1.Items.Add(agentsMenu);
		}

		internal void ShowAgentQueue()
		{
			if (agentQueueForm == null || agentQueueForm.IsDisposed)
			{
				agentQueueForm = new FormAgentQueue(this);
				agentQueueForm.FormClosed += delegate
				{
					if (agentAreaPicker == agentQueueForm)
					{
						agentAreaPicker = null;
						entityBox1.Cursor = Cursors.Default;
					}
					agentQueueForm = null;
				};
				agentQueueForm.Show(this);
			}
			else
			{
				if (agentQueueForm.WindowState == FormWindowState.Minimized)
					agentQueueForm.WindowState = FormWindowState.Normal;
				agentQueueForm.Activate();
			}
		}

		internal void ShowAgentApiSettings(IWin32Window owner)
		{
			using (var dialog = new FormAgentApiSettings(agentConfig))
			{
				if (dialog.ShowDialog(owner) == DialogResult.OK)
				{
					try
					{
						ApplyAgentConfig(dialog.ResultConfig);
					}
					catch (Exception ex)
					{
						MessageBox.Show(owner, "Failed to apply Agent API settings: " + ex.Message,
							"Agent API", MessageBoxButtons.OK, MessageBoxIcon.Error);
					}
				}
			}
		}

		internal void SetAgentApiEnabled(bool enabled)
		{
			AgentApiConfig next = agentConfig.Clone();
			next.Enabled = enabled;
			try
			{
				ApplyAgentConfig(next);
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, "Failed to apply Agent API settings: " + ex.Message,
					"Agent API", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		internal void ApplyAgentConfig(AgentApiConfig config)
		{
			AgentConfigStore.Save(config);
			agentConfig = config.Clone();
			StopAgentServer();

			if (agentConfig.Enabled)
				StartAgentServer();

			if (agentQueueForm != null && !agentQueueForm.IsDisposed)
				agentQueueForm.RefreshAgentHeader();
		}

		private void StartAgentServer()
		{
			agentServerError = null;
			if (!agentConfig.Enabled || agentServer != null)
				return;

			try
			{
				var server = new AgentHttpServer(agentConfig.Port, HandleAgentHttpRequest);
				server.Start();
				agentServer = server;

				if (agentStore != null)
				{
					agentStore.AddJournal(null, null, "api.started", "info",
						"Agent API started at " + agentConfig.Endpoint);
				}
			}
			catch (Exception ex)
			{
				agentServer = null;
				agentServerError = ex.Message;

				if (agentStore != null)
				{
					try
					{
						agentStore.AddJournal(null, null, "api.error", "error",
							"Agent API failed to start on port " + agentConfig.Port + ": " + ex.Message);
					}
					catch { }
				}
			}

			if (agentQueueForm != null && !agentQueueForm.IsDisposed)
				agentQueueForm.RefreshAgentHeader();
		}

		private void StopAgentServer()
		{
			if (agentServer == null)
				return;

			AgentHttpServer server = agentServer;
			agentServer = null;

			try { server.Stop(); }
			catch { }
			try { server.Dispose(); }
			catch { }

			if (agentStore != null)
			{
				try
				{
					agentStore.AddJournal(null, null, "api.stopped", "info", "Agent API stopped.");
				}
				catch { }
			}

			agentServerError = null;
		}

		internal string GetAgentConnectionInfo()
		{
			return agentConfig != null ? agentConfig.BuildConnectionInfo() : "";
		}

		private void CopyAgentConnectionInfoToClipboard()
		{
			try
			{
				Clipboard.SetText(GetAgentConnectionInfo());
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, "Failed to copy connection info: " + ex.Message,
					"Agent API", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		// ------------------------------------------------------------------------------------
		// Area selection on the canvas
		// ------------------------------------------------------------------------------------

		internal void BeginAgentAreaSelection(FormAgentQueue form)
		{
			if (form == null || form.IsDisposed)
				return;

			agentAreaPicker = form;
			entityBox1.Mode = EntityMode.Selection;
			SelectionButtonHighlight();
			entityBox1.Cursor = Cursors.Cross;

			if (WindowState == FormWindowState.Minimized)
				WindowState = FormWindowState.Normal;

			Activate();
			entityBox1.Focus();
		}

		internal void CancelAgentAreaSelection(FormAgentQueue form)
		{
			if (agentAreaPicker == form)
			{
				agentAreaPicker = null;
				entityBox1.Cursor = Cursors.Default;
			}
		}

		// ------------------------------------------------------------------------------------
		// Entity identity mapping
		// ------------------------------------------------------------------------------------

		private void AgentSyncEntityIds(List<Entity> all)
		{
			var live = new HashSet<Entity>(all);
			var stale = new List<Entity>();
			foreach (Entity key in agentEntityToId.Keys)
			{
				if (!live.Contains(key))
					stale.Add(key);
			}

			foreach (Entity entity in stale)
			{
				string id;
				if (agentEntityToId.TryGetValue(entity, out id))
				{
					agentEntityToId.Remove(entity);
					agentIdToEntity.Remove(id);
				}
			}

			foreach (Entity entity in all)
			{
				if (!agentEntityToId.ContainsKey(entity))
				{
					string id = "e" + agentNextEntityId.ToString(CultureInfo.InvariantCulture);
					agentNextEntityId++;
					agentEntityToId[entity] = id;
					agentIdToEntity[id] = entity;
				}
			}
		}

		private Entity AgentFindEntity(string id)
		{
			List<Entity> all = entityBox1.GetEntities();
			AgentSyncEntityIds(all);

			Entity entity;
			if (string.IsNullOrEmpty(id) || !agentIdToEntity.TryGetValue(id, out entity))
				throw new AgentApiException(404, "Entity '" + id + "' was not found. Use GET /entities to list entity ids.");

			return entity;
		}

		private void AgentNotifyEntitiesChanged()
		{
			entityBox1.Invalidate();
			EntityCountChanged(entityBox1, EventArgs.Empty);
			PopulateTree();

			if (propertyGrid2.SelectedObject != null)
			{
				var selected = propertyGrid2.SelectedObject as Entity;
				if (selected != null && !entityBox1.GetEntities().Contains(selected))
					propertyGrid2.SelectedObject = null;
				else
					propertyGrid2.Refresh();
			}
		}

		private void AgentLogForContext(string kind, string level, string message)
		{
			if (agentStore == null)
				return;

			int? taskId = agentContextTaskId;
			if (taskId.HasValue && agentStore.GetTask(taskId.Value) == null)
				taskId = null;

			try
			{
				agentStore.AddJournal(taskId, agentContextAgent, kind, level, message);
			}
			catch
			{
			}
		}

		// ------------------------------------------------------------------------------------
		// Entity JSON mapping
		// ------------------------------------------------------------------------------------

		private static bool AgentIsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}

		private static float AgentFloatValue(object value, string field)
		{
			if (value == null || value is bool)
				throw new AgentApiException(400, "Field '" + field + "' must be a number.");

			try
			{
				double d = Convert.ToDouble(value, CultureInfo.InvariantCulture);
				if (double.IsNaN(d) || double.IsInfinity(d) || d > float.MaxValue || d < float.MinValue)
					throw new AgentApiException(400, "Field '" + field + "' is outside the valid number range.");
				return (float)d;
			}
			catch (AgentApiException)
			{
				throw;
			}
			catch
			{
				throw new AgentApiException(400, "Field '" + field + "' must be a number.");
			}
		}

		private static int AgentIntValue(object value, string field)
		{
			if (value == null || value is bool)
				throw new AgentApiException(400, "Field '" + field + "' must be an integer.");

			try
			{
				return Convert.ToInt32(value, CultureInfo.InvariantCulture);
			}
			catch
			{
				throw new AgentApiException(400, "Field '" + field + "' must be an integer.");
			}
		}

		private static string AgentStringValue(object value, string field)
		{
			if (value == null)
				return null;
			string s = value as string;
			if (s == null)
				throw new AgentApiException(400, "Field '" + field + "' must be a string.");
			return s;
		}

		private static bool AgentBoolValue(object value, string field)
		{
			if (value is bool)
				return (bool)value;
			if (value is string)
			{
				bool parsed;
				if (bool.TryParse((string)value, out parsed))
					return parsed;
			}
			throw new AgentApiException(400, "Field '" + field + "' must be true or false.");
		}

		private static EntityType AgentParseEntityType(object value)
		{
			string text = AgentStringValue(value, "type");
			if (text == null)
				throw new AgentApiException(400, "Field 'type' is required and must be an EntityType name.");

			EntityType type;
			if (!Enum.TryParse(text.Trim(), true, out type) || !Enum.IsDefined(typeof(EntityType), type))
				throw new AgentApiException(400, "Unknown entity type '" + text + "'. Use GET /context to list valid entity types.");
			if (type == EntityType.Root)
				throw new AgentApiException(400, "Entity type 'Root' is not allowed. Use GET /context to list valid entity types.");

			return type;
		}

		private static TextAlignment AgentParseAlignment(object value, string field)
		{
			string text = AgentStringValue(value, field) ?? "";
			TextAlignment result;
			if (!Enum.TryParse(text.Trim(), true, out result) || !Enum.IsDefined(typeof(TextAlignment), result))
				throw new AgentApiException(400, "Unknown value for '" + field + "'. Valid values: " + string.Join(", ", Enum.GetNames(typeof(TextAlignment))));
			return result;
		}

		private static Color AgentParseColor(object value, string field)
		{
			if (value == null)
				return Color.Empty;

			string text = AgentStringValue(value, field);
			if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
				return Color.Empty;

			try
			{
				return ColorTranslator.FromHtml(text.Trim());
			}
			catch
			{
				throw new AgentApiException(400, "Field '" + field + "' must be a color name or #RRGGBB value.");
			}
		}

		private static Font AgentParseFont(object value, string field)
		{
			if (value == null)
				return null;

			string text = AgentStringValue(value, field);
			if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
				return null;

			Font font = FontXmlConverter.ConvertToFont(text);
			if (font == null)
				throw new AgentApiException(400, "Field '" + field + "' contains an invalid font description.");

			// FontConverter silently falls back to a default font for unknown input, so verify
			// that the value round-trips. Values returned by GET /entities always pass.
			string canonical = FontXmlConverter.ConvertToString(font);
			if (!string.Equals((canonical ?? "").Trim(), text.Trim(), StringComparison.OrdinalIgnoreCase))
				throw new AgentApiException(400, "Field '" + field + "' contains an invalid font description. Use a value previously returned by GET /entities.");
			return font;
		}

		private static List<PointF> AgentParsePathPoints(object value, string field)
		{
			if (value == null)
				return null;

			var list = value as System.Collections.IList;
			if (list == null)
				throw new AgentApiException(400, "Field '" + field + "' must be an array of points ({x,y} objects or [x,y] pairs).");
			if (list.Count == 0)
				return null;

			bool structured = list[0] is IDictionary<string, object> || list[0] is System.Collections.IList;
			var result = new List<PointF>();

			if (structured)
			{
				for (int i = 0; i < list.Count; i++)
				{
					var dict = list[i] as IDictionary<string, object>;
					if (dict != null)
					{
						object xv;
						object yv;
						if (!AgentJson.TryGet(dict, "x", out xv) || !AgentJson.TryGet(dict, "y", out yv))
							throw new AgentApiException(400, "Field '" + field + "'[" + i + "] must contain x and y.");
						result.Add(new PointF(AgentFloatValue(xv, field + "[" + i + "].x"), AgentFloatValue(yv, field + "[" + i + "].y")));
						continue;
					}

					var pair = list[i] as System.Collections.IList;
					if (pair != null && pair.Count >= 2)
					{
						result.Add(new PointF(AgentFloatValue(pair[0], field + "[" + i + "][0]"), AgentFloatValue(pair[1], field + "[" + i + "][1]")));
						continue;
					}

					throw new AgentApiException(400, "Field '" + field + "'[" + i + "] must be a point ({x,y} or [x,y]).");
				}
			}
			else
			{
				if (list.Count % 2 != 0)
					throw new AgentApiException(400, "Field '" + field + "' must contain an even number of flat coordinates [x1,y1,x2,y2,...].");
				for (int i = 0; i + 1 < list.Count; i += 2)
				{
					result.Add(new PointF(AgentFloatValue(list[i], field + "[" + i + "]"), AgentFloatValue(list[i + 1], field + "[" + (i + 1) + "]")));
				}
			}

			return result;
		}

		private static List<EntityType> AgentParseEntityTypeList(object value, string field)
		{
			if (value == null)
				return null;

			var list = value as System.Collections.IList;
			if (list == null)
				throw new AgentApiException(400, "Field '" + field + "' must be an array of EntityType names.");

			var result = new List<EntityType>();
			for (int i = 0; i < list.Count; i++)
			{
				string text = AgentStringValue(list[i], field + "[" + i + "]");
				EntityType type;
				if (text == null || !Enum.TryParse(text.Trim(), true, out type) || !Enum.IsDefined(typeof(EntityType), type))
					throw new AgentApiException(400, "Unknown EntityType '" + text + "' in field '" + field + "'.");
				result.Add(type);
			}
			return result;
		}

		private static Entity AgentCloneScalar(Entity src)
		{
			var copy = new Entity();
			copy.Label = src.Label;
			copy.LambdaWidth = src.LambdaWidth;
			copy.LambdaHeight = src.LambdaHeight;
			copy.LambdaX = src.LambdaX;
			copy.LambdaY = src.LambdaY;
			copy.LambdaEndX = src.LambdaEndX;
			copy.LambdaEndY = src.LambdaEndY;
			copy.Type = src.Type;
			copy.Selected = src.Selected;
			copy.ColorOverride = src.ColorOverride;
			copy.FontOverride = src.FontOverride;
			copy.LabelAlignment = src.LabelAlignment;
			copy.Priority = src.Priority;
			copy.WidthOverride = src.WidthOverride;
			copy.Module = src.Module;
			copy.Visible = src.Visible;

			if (src.PathPoints != null)
				copy.PathPoints = new List<PointF>(src.PathPoints);
			if (src.TraverseBlackList != null)
				copy.TraverseBlackList = new List<EntityType>(src.TraverseBlackList);

			return copy;
		}

		private static void AgentCopyScalar(Entity src, Entity dst)
		{
			dst.Type = src.Type;
			dst.Label = src.Label;
			dst.LambdaX = src.LambdaX;
			dst.LambdaY = src.LambdaY;
			dst.LambdaEndX = src.LambdaEndX;
			dst.LambdaEndY = src.LambdaEndY;
			dst.LambdaWidth = src.LambdaWidth;
			dst.LambdaHeight = src.LambdaHeight;
			dst.Priority = src.Priority;
			dst.WidthOverride = src.WidthOverride;
			dst.ColorOverride = src.ColorOverride;
			dst.FontOverride = src.FontOverride;
			dst.LabelAlignment = src.LabelAlignment;
			dst.PathPoints = src.PathPoints != null ? new List<PointF>(src.PathPoints) : null;
			dst.TraverseBlackList = src.TraverseBlackList != null ? new List<EntityType>(src.TraverseBlackList) : null;
			dst.Module = src.Module;
			dst.Visible = src.Visible;
			dst.Selected = src.Selected;
		}

		private Entity AgentCreateDefaultEntity(EntityType type)
		{
			var e = new Entity();
			e.Type = type;

			if (e.IsVias())
			{
				e.LambdaWidth = 1;
				e.LambdaHeight = 1;
				e.Priority = entityBox1.ViasPriority;
				e.ColorOverride = entityBox1.ViasOverrideColor;
				e.WidthOverride = 0;
				e.Label = "";
				if (type == EntityType.ViasGround)
					e.Label = entityBox1.ViasGroundText;
				else if (type == EntityType.ViasPower)
					e.Label = entityBox1.ViasPowerText;
			}
			else if (e.IsWire())
			{
				e.LambdaWidth = 1;
				e.LambdaHeight = 1;
				e.Priority = entityBox1.WirePriority;
				e.ColorOverride = entityBox1.WireOverrideColor;
				e.WidthOverride = 0;
				e.Label = "";
			}
			else if (e.IsCell())
			{
				e.LambdaWidth = 1;
				e.LambdaHeight = 1;
				e.LambdaEndX = 1;
				e.LambdaEndY = 1;
				e.Priority = entityBox1.CellPriority;
				e.ColorOverride = entityBox1.CellOverrideColor;
				e.Label = "";
			}
			else if (type == EntityType.Region)
			{
				e.Priority = entityBox1.RegionPriority;
				e.ColorOverride = entityBox1.RegionOverrideColor;
				e.Label = "";
			}
			else if (type == EntityType.Layer)
			{
				e.Label = "Layer";
				e.Priority = 0;
			}
			else if (type == EntityType.Beacon)
			{
				e.Label = "Beacon" + (entityBox1.GetBeaconCount() + 1).ToString(CultureInfo.InvariantCulture);
				e.LambdaWidth = 1;
				e.LambdaHeight = 1;
				e.Priority = entityBox1.BeaconPriority;
				e.ColorOverride = Color.Black;
			}
			else
			{
				e.Label = "";
			}

			return e;
		}

		private static void AgentApplyEntityPatch(Entity target, IDictionary<string, object> body)
		{
			foreach (var pair in body)
			{
				string key = pair.Key;
				string lower = key.ToLowerInvariant();
				object value = pair.Value;

				switch (lower)
				{
					case "type":
						target.Type = AgentParseEntityType(value);
						break;
					case "label":
						target.Label = AgentStringValue(value, key) ?? "";
						break;
					case "lambdax":
					case "x":
						target.LambdaX = AgentFloatValue(value, key);
						break;
					case "lambday":
					case "y":
						target.LambdaY = AgentFloatValue(value, key);
						break;
					case "lambdaendx":
					case "endx":
						target.LambdaEndX = AgentFloatValue(value, key);
						break;
					case "lambdaendy":
					case "endy":
						target.LambdaEndY = AgentFloatValue(value, key);
						break;
					case "lambdawidth":
					case "width":
						target.LambdaWidth = AgentFloatValue(value, key);
						break;
					case "lambdaheight":
					case "height":
						target.LambdaHeight = AgentFloatValue(value, key);
						break;
					case "priority":
						target.Priority = AgentIntValue(value, key);
						break;
					case "widthoverride":
						target.WidthOverride = AgentIntValue(value, key);
						break;
					case "coloroverride":
						target.ColorOverride = AgentParseColor(value, key);
						break;
					case "fontoverride":
						target.FontOverride = AgentParseFont(value, key);
						break;
					case "labelalignment":
						target.LabelAlignment = AgentParseAlignment(value, key);
						break;
					case "pathpoints":
						target.PathPoints = AgentParsePathPoints(value, key);
						break;
					case "traverseblacklist":
						target.TraverseBlackList = AgentParseEntityTypeList(value, key);
						break;
					case "module":
						string module = AgentStringValue(value, key);
						target.Module = string.IsNullOrEmpty(module) ? null : module;
						break;
					case "visible":
						target.Visible = AgentBoolValue(value, key);
						break;
					case "selected":
						target.Selected = AgentBoolValue(value, key);
						break;
					case "parentid":
						// Resolved separately because it changes the entity tree.
						break;
					default:
						throw new AgentApiException(400, "Unknown field '" + key + "'. Supported fields: type, label, lambdaX, lambdaY, lambdaEndX, lambdaEndY, lambdaWidth, lambdaHeight, priority, widthOverride, colorOverride, fontOverride, labelAlignment, pathPoints, traverseBlackList, module, visible, selected, parentId.");
				}
			}
		}

		private static void AgentValidateEntity(Entity e)
		{
			if (e.Type == EntityType.Root)
				throw new AgentApiException(400, "Entity type 'Root' is not allowed.");

			if (!AgentIsFinite(e.LambdaX) || !AgentIsFinite(e.LambdaY) ||
				!AgentIsFinite(e.LambdaEndX) || !AgentIsFinite(e.LambdaEndY) ||
				!AgentIsFinite(e.LambdaWidth) || !AgentIsFinite(e.LambdaHeight))
				throw new AgentApiException(400, "Entity coordinates must be finite numbers.");

			if (e.LambdaWidth < 0 || e.LambdaHeight < 0)
				throw new AgentApiException(400, "Entity lambdaWidth and lambdaHeight must not be negative.");

			if (e.IsCell() && (e.LambdaWidth <= 0 || e.LambdaHeight <= 0))
				throw new AgentApiException(400, "Cell-like entities must have positive lambdaWidth and lambdaHeight.");

			if (e.Type == EntityType.Region && (e.PathPoints == null || e.PathPoints.Count < 3))
				throw new AgentApiException(400, "A Region requires pathPoints with at least 3 points.");

			if (e.PathPoints != null)
			{
				foreach (PointF point in e.PathPoints)
				{
					if (!AgentIsFinite(point.X) || !AgentIsFinite(point.Y))
						throw new AgentApiException(400, "Entity pathPoints must contain finite coordinates.");
				}
			}
		}

		private Dictionary<string, object> AgentDescribeEntity(Entity e)
		{
			string id;
			if (!agentEntityToId.TryGetValue(e, out id))
			{
				AgentSyncEntityIds(entityBox1.GetEntities());
				id = agentEntityToId[e];
			}

			string parentId = null;
			if (e.parent != null && e.parent != entityBox1.root)
			{
				if (!agentEntityToId.TryGetValue(e.parent, out parentId))
					parentId = null;
			}

			string color = null;
			if (!e.ColorOverride.IsEmpty)
			{
				try { color = ColorTranslator.ToHtml(e.ColorOverride); }
				catch { color = null; }
			}

			string font = null;
			if (e.FontOverride != null)
			{
				try { font = FontXmlConverter.ConvertToString(e.FontOverride); }
				catch { font = null; }
			}

			var points = new List<Dictionary<string, object>>();
			if (e.PathPoints != null)
			{
				foreach (PointF p in e.PathPoints)
				{
					points.Add(new Dictionary<string, object>
					{
						{ "x", p.X },
						{ "y", p.Y },
					});
				}
			}

			var blackList = new List<string>();
			if (e.TraverseBlackList != null)
			{
				foreach (EntityType t in e.TraverseBlackList)
					blackList.Add(t.ToString());
			}

			return new Dictionary<string, object>
			{
				{ "id", id },
				{ "type", e.Type.ToString() },
				{ "label", e.Label ?? "" },
				{ "parentId", parentId },
				{ "lambdaX", e.LambdaX },
				{ "lambdaY", e.LambdaY },
				{ "lambdaEndX", e.LambdaEndX },
				{ "lambdaEndY", e.LambdaEndY },
				{ "lambdaWidth", e.LambdaWidth },
				{ "lambdaHeight", e.LambdaHeight },
				{ "priority", e.Priority },
				{ "widthOverride", e.WidthOverride },
				{ "colorOverride", color },
				{ "fontOverride", font },
				{ "labelAlignment", e.LabelAlignment.ToString() },
				{ "pathPoints", points },
				{ "traverseBlackList", blackList },
				{ "module", e.Module },
				{ "visible", e.Visible },
				{ "selected", e.Selected },
			};
		}

		// ------------------------------------------------------------------------------------
		// Entity operations exposed to the API
		// ------------------------------------------------------------------------------------

		private List<Dictionary<string, object>> AgentListEntities()
		{
			List<Entity> all = entityBox1.GetEntities();
			AgentSyncEntityIds(all);

			var result = new List<Dictionary<string, object>>();
			foreach (Entity entity in all)
				result.Add(AgentDescribeEntity(entity));
			return result;
		}

		private Dictionary<string, object> AgentGetEntity(string id)
		{
			return AgentDescribeEntity(AgentFindEntity(id));
		}

		private Dictionary<string, object> AgentCreateEntity(Dictionary<string, object> body)
		{
			object rawType;
			if (!AgentJson.TryGet(body, "type", out rawType) || rawType == null)
				throw new AgentApiException(400, "Field 'type' is required. Use GET /context to list valid entity types.");

			EntityType type = AgentParseEntityType(rawType);
			Entity parent = entityBox1.root;

			object rawParent;
			if (AgentJson.TryGet(body, "parentId", out rawParent) && rawParent != null)
			{
				string parentText = AgentStringValue(rawParent, "parentId");
				if (!string.IsNullOrWhiteSpace(parentText))
					parent = AgentFindEntity(parentText.Trim());
			}

			Entity entity = AgentCreateDefaultEntity(type);
			AgentApplyEntityPatch(entity, body);
			AgentValidateEntity(entity);

			entity.parent = parent;
			entity.SetParentControl(entityBox1);
			parent.Children.Add(entity);

			AgentSyncEntityIds(entityBox1.GetEntities());
			string id = agentEntityToId[entity];
			string label = entity.Label ?? "";
			string message = "Created " + entity.Type + " " + id + (label.Length > 0 ? " (\"" + AgentJson.Shorten(label, 80) + "\")" : "") + ".";

			AgentNotifyEntitiesChanged();
			AgentLogForContext("entity.create", "info", message);

			return AgentDescribeEntity(entity);
		}

		private Dictionary<string, object> AgentUpdateEntity(string id, Dictionary<string, object> body)
		{
			if (body == null || body.Count == 0)
				throw new AgentApiException(400, "JSON body must contain at least one field to update.");

			Entity entity = AgentFindEntity(id);

			object rawParent;
			bool hasParent = AgentJson.TryGet(body, "parentId", out rawParent);
			Entity newParent = null;

			if (hasParent)
			{
				if (rawParent == null)
				{
					newParent = entityBox1.root;
				}
				else
				{
					string parentText = AgentStringValue(rawParent, "parentId");
					newParent = string.IsNullOrWhiteSpace(parentText) ? entityBox1.root : AgentFindEntity(parentText.Trim());
				}

				if (newParent == entity)
					throw new AgentApiException(400, "An entity cannot be its own parent.");

				Entity p = newParent;
				while (p != null)
				{
					if (p == entity)
						throw new AgentApiException(400, "Cannot move an entity into its own subtree.");
					p = p.parent;
				}
			}

			Entity temp = AgentCloneScalar(entity);
			AgentApplyEntityPatch(temp, body);
			AgentValidateEntity(temp);

			bool reparent = hasParent && newParent != entity.parent;

			AgentCopyScalar(temp, entity);

			if (reparent)
			{
				if (entity.parent != null)
					entity.parent.Children.Remove(entity);
				entity.parent = newParent;
				newParent.Children.Add(entity);
			}

			AgentSyncEntityIds(entityBox1.GetEntities());
			string changed = string.Join(", ", body.Keys.ToArray());
			AgentNotifyEntitiesChanged();
			AgentLogForContext("entity.update", "info",
				"Updated " + entity.Type + " " + id + ": " + changed + ".");

			return AgentDescribeEntity(entity);
		}

		private Dictionary<string, object> AgentDeleteEntity(string id)
		{
			Entity entity = AgentFindEntity(id);

			var removed = new List<Entity>();
			entityBox1.GetEntitiesRecursive(entity, removed);
			var removedIds = new List<string>();
			foreach (Entity e in removed)
			{
				string eid;
				if (agentEntityToId.TryGetValue(e, out eid))
					removedIds.Add(eid);
			}

			Entity destination = entityBox1.GetDestinationNode();
			bool destinationRemoved = false;
			Entity p = destination;
			while (p != null)
			{
				if (p == entity)
				{
					destinationRemoved = true;
					break;
				}
				p = p.parent;
			}
			if (destinationRemoved)
				entityBox1.SetDestinationNode(entity.parent != null ? entity.parent : entityBox1.root);

			Entity parent = entity.parent;
			if (parent != null)
				parent.Children.Remove(entity);
			else
				entityBox1.root.Children.Remove(entity);

			entity.parent = null;
			AgentSyncEntityIds(entityBox1.GetEntities());
			AgentNotifyEntitiesChanged();
			AgentLogForContext("entity.delete", "info",
				"Deleted " + entity.Type + " " + id + (removed.Count > 1 ? " with " + (removed.Count - 1) + " child entity(ies)" : "") + ".");

			return new Dictionary<string, object>
			{
				{ "id", id },
				{ "deleted", removed.Count },
				{ "deletedIds", removedIds },
			};
		}

		private List<string> AgentSetSelection(Dictionary<string, object> body)
		{
			string mode = "replace";
			object rawMode;
			if (AgentJson.TryGet(body, "mode", out rawMode) && rawMode != null)
				mode = (AgentStringValue(rawMode, "mode") ?? "replace").Trim().ToLowerInvariant();

			var ids = new List<string>();
			object rawIds;
			if (AgentJson.TryGet(body, "ids", out rawIds) && rawIds != null)
			{
				var list = rawIds as System.Collections.IList;
				if (list == null)
					throw new AgentApiException(400, "Field 'ids' must be an array of entity ids.");
				foreach (object item in list)
				{
					string s = AgentStringValue(item, "ids");
					if (string.IsNullOrWhiteSpace(s))
						throw new AgentApiException(400, "Field 'ids' must contain entity id strings.");
					ids.Add(s.Trim());
				}
			}

			if (mode == "clear")
			{
				entityBox1.RemoveSelection();
			}
			else if (mode == "replace" || mode == "add")
			{
				var entities = new List<Entity>();
				foreach (string id in ids)
					entities.Add(AgentFindEntity(id));

				if (mode == "replace")
					entityBox1.RemoveSelection();

				foreach (Entity e in entities)
					entityBox1.SelectEntity(e);
			}
			else if (mode == "remove")
			{
				foreach (string id in ids)
				{
					Entity e = AgentFindEntity(id);
					e.Selected = false;
				}
			}
			else
			{
				throw new AgentApiException(400, "Field 'mode' must be replace, add, remove or clear.");
			}

			entityBox1.Invalidate();
			if (propertyGrid2.SelectedObject != null)
				propertyGrid2.Refresh();

			return entityBox1.GetSelected().Select(e => agentEntityToId.ContainsKey(e) ? agentEntityToId[e] : null).Where(s => s != null).ToList();
		}

		private List<string> AgentGetSelectedIds()
		{
			AgentSyncEntityIds(entityBox1.GetEntities());
			var ids = new List<string>();
			foreach (Entity e in entityBox1.GetSelected())
			{
				string id;
				if (agentEntityToId.TryGetValue(e, out id))
					ids.Add(id);
			}
			return ids;
		}

		// ------------------------------------------------------------------------------------
		// Context and loaded image
		// ------------------------------------------------------------------------------------

		private Dictionary<string, object> AgentGetContext()
		{
			List<Entity> all = entityBox1.GetEntities();
			AgentSyncEntityIds(all);

			int vias = 0;
			int wires = 0;
			int cells = 0;
			foreach (Entity e in all)
			{
				if (e.IsVias()) vias++;
				else if (e.IsWire()) wires++;
				else if (e.IsCell()) cells++;
			}

			Size imageSize = entityBox1.GetLoadedImageSize();
			bool hasImage = entityBox1.HasLoadedImage;

			var canvas = new Dictionary<string, object>
			{
				{ "imageLoaded", hasImage },
				{ "imageWidth", hasImage ? imageSize.Width : 0 },
				{ "imageHeight", hasImage ? imageSize.Height : 0 },
				{ "lambda", entityBox1.Lambda },
				{ "entityCount", all.Count },
				{ "vias", vias },
				{ "wires", wires },
				{ "cells", cells },
				{ "selectedIds", AgentGetSelectedIds() },
				{ "destinationId", GetAgentEntityIdOrNull(entityBox1.GetDestinationNode()) },
				{ "units", "Lambda coordinates; image pixels = lambda * canvas.lambda; task areas are in Lambda units." },
			};

			var entityTypes = new List<string>();
			foreach (string name in Enum.GetNames(typeof(EntityType)))
			{
				if (name != EntityType.Root.ToString())
					entityTypes.Add(name);
			}

			return new Dictionary<string, object>
			{
				{ "canvas", canvas },
				{ "entityTypes", entityTypes },
				{ "labelAlignments", Enum.GetNames(typeof(TextAlignment)) },
				{ "taskStatuses", new[] { "pending", "in_progress", "completed", "failed", "canceled" } },
				{ "taskCounts", agentStore.GetCounts() },
			};
		}

		private string GetAgentEntityIdOrNull(Entity entity)
		{
			if (entity == null || entity == entityBox1.root)
				return null;
			string id;
			return agentEntityToId.TryGetValue(entity, out id) ? id : null;
		}

		private AgentHttpResponse AgentGetImageResponse(Dictionary<string, string> query)
		{
			Size imageSize = entityBox1.GetLoadedImageSize();
			if (!entityBox1.HasLoadedImage || imageSize.Width <= 0 || imageSize.Height <= 0)
				return AgentHttpResponse.Error(404, "No image is loaded in Deroute.");

			int x = 0;
			int y = 0;
			int width = imageSize.Width;
			int height = imageSize.Height;

			Func<string, string> getQ = delegate(string key)
			{
				if (query == null)
					return null;
				foreach (var pair in query)
				{
					if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
						return pair.Value;
				}
				return null;
			};

			int taskId;
			string taskIdText = getQ("taskId");
			bool hasExplicitCrop = getQ("x") != null || getQ("y") != null || getQ("width") != null || getQ("height") != null;

			if (!hasExplicitCrop && !string.IsNullOrEmpty(taskIdText))
			{
				if (!int.TryParse(taskIdText, NumberStyles.Integer, CultureInfo.InvariantCulture, out taskId))
					throw new AgentApiException(400, "Parameter 'taskId' must be an integer task id.");

				AgentTask task = agentStore.GetTask(taskId);
				if (task == null)
					throw new AgentApiException(404, "Task #" + taskId + " was not found.");
				if (task.Area != null)
				{
					float scale = entityBox1.Lambda;
					x = (int)Math.Floor(task.Area.X * scale);
					y = (int)Math.Floor(task.Area.Y * scale);
					int right = (int)Math.Ceiling((task.Area.X + task.Area.Width) * scale);
					int bottom = (int)Math.Ceiling((task.Area.Y + task.Area.Height) * scale);
					width = right - x;
					height = bottom - y;
				}
			}
			else if (hasExplicitCrop)
			{
				string sx = getQ("x");
				string sy = getQ("y");
				string sw = getQ("width");
				string sh = getQ("height");
				try
				{
					if (!string.IsNullOrEmpty(sx)) x = int.Parse(sx, CultureInfo.InvariantCulture);
					if (!string.IsNullOrEmpty(sy)) y = int.Parse(sy, CultureInfo.InvariantCulture);
					if (!string.IsNullOrEmpty(sw)) width = int.Parse(sw, CultureInfo.InvariantCulture);
					else if (!string.IsNullOrEmpty(sx)) width = Math.Max(1, imageSize.Width - x);
					if (!string.IsNullOrEmpty(sh)) height = int.Parse(sh, CultureInfo.InvariantCulture);
					else if (!string.IsNullOrEmpty(sy)) height = Math.Max(1, imageSize.Height - y);
				}
				catch
				{
					throw new AgentApiException(400, "Crop parameters x, y, width and height must be integers (image pixels).");
				}
			}

			int padding = 0;
			string paddingText = getQ("padding");
			if (!string.IsNullOrEmpty(paddingText))
			{
				if (!int.TryParse(paddingText, NumberStyles.Integer, CultureInfo.InvariantCulture, out padding) || padding < 0 || padding > 10000)
					throw new AgentApiException(400, "Parameter 'padding' must be a non-negative integer (image pixels).");
			}

			x -= padding;
			y -= padding;
			width += padding * 2;
			height += padding * 2;

			Rectangle crop = Rectangle.Intersect(new Rectangle(x, y, width, height),
				new Rectangle(0, 0, imageSize.Width, imageSize.Height));
			if (crop.Width <= 0 || crop.Height <= 0)
				throw new AgentApiException(400, "The crop rectangle does not intersect the loaded image.");

			int maxSize = 0;
			string maxSizeText = getQ("maxSize");
			if (!string.IsNullOrEmpty(maxSizeText))
			{
				if (!int.TryParse(maxSizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out maxSize) || maxSize < 16 || maxSize > 8192)
					throw new AgentApiException(400, "Parameter 'maxSize' must be an integer in range 16..8192.");
			}

			double zoom = 1.0;
			if (maxSize > 0)
				zoom = Math.Min(1.0, (double)maxSize / Math.Max(crop.Width, crop.Height));

			int outWidth = Math.Max(1, (int)Math.Round(crop.Width * zoom));
			int outHeight = Math.Max(1, (int)Math.Round(crop.Height * zoom));

			using (Bitmap source = entityBox1.GetLoadedImageCopy())
			{
				if (source == null)
					return AgentHttpResponse.Error(404, "No image is loaded in Deroute.");

				using (var result = new Bitmap(outWidth, outHeight, PixelFormat.Format32bppArgb))
				{
					using (Graphics g = Graphics.FromImage(result))
					{
						g.InterpolationMode = outWidth == crop.Width ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
						g.PixelOffsetMode = PixelOffsetMode.HighQuality;
						g.DrawImage(source, new Rectangle(0, 0, outWidth, outHeight), crop, GraphicsUnit.Pixel);
					}

					using (var memory = new MemoryStream())
					{
						result.Save(memory, ImageFormat.Png);
						var headers = new Dictionary<string, string>
						{
							{ "X-Image-Original-Width", imageSize.Width.ToString(CultureInfo.InvariantCulture) },
							{ "X-Image-Original-Height", imageSize.Height.ToString(CultureInfo.InvariantCulture) },
							{ "X-Image-Source-X", crop.X.ToString(CultureInfo.InvariantCulture) },
							{ "X-Image-Source-Y", crop.Y.ToString(CultureInfo.InvariantCulture) },
							{ "X-Image-Source-Width", crop.Width.ToString(CultureInfo.InvariantCulture) },
							{ "X-Image-Source-Height", crop.Height.ToString(CultureInfo.InvariantCulture) },
							{ "X-Image-Width", outWidth.ToString(CultureInfo.InvariantCulture) },
							{ "X-Image-Height", outHeight.ToString(CultureInfo.InvariantCulture) },
							{ "X-Image-Lambda", entityBox1.Lambda.ToString(CultureInfo.InvariantCulture) },
						};
						return AgentHttpResponse.Binary(200, "image/png", memory.ToArray(), headers);
					}
				}
			}
		}
	}
}
