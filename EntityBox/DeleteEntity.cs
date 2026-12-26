// Deletion

using System.Collections.Generic;

namespace System.Windows.Forms
{
	public partial class EntityBox : Control
	{
		// Optimization: batch removals (DeleteGarbage over hundreds of thousands
		// of entities) must not fire OnEntityCountChanged per entity - each event
		// triggers a full tree rebuild in FormMain (seconds of UI freeze each).
		private bool suppressCountEvents = false;

		public void DeleteAllEntites()
		{
			foreach (Entity entity in GetEntities())
			{
				OnEntityRemove?.Invoke(this, entity, EventArgs.Empty);
			}

			root.Children.Clear();
			Invalidate();

			OnEntityCountChanged?.Invoke(this, EventArgs.Empty);

			SetDestinationNode(root);
		}

		public void DeleteSelected()
		{
			bool UpdateRequired = false;
			List<Entity> pendingDelete = new List<Entity>();

			foreach (Entity entity in GetEntities())
			{
				if (entity.Selected == true)
				{
					pendingDelete.Add(entity);
					UpdateRequired = true;
				}
			}

			foreach (Entity entity in pendingDelete)
			{
				OnEntityRemove?.Invoke(this, entity, EventArgs.Empty);

				bool contains;
				HierarchyContainsDestinationNodeRecursive(entity, out contains);

				if (contains)
				{
					SetDestinationNode(entity.parent != null ? entity.parent : root);
				}

				if (entity.parent != null)
    					entity.parent.Children.Remove(entity);
				else
					root.Children.Remove(entity);
			}

			if (UpdateRequired == true)
			{
				Invalidate();

				OnEntityCountChanged?.Invoke(this, EventArgs.Empty);
			}

			if (entityGrid != null)
				entityGrid.SelectedObject = null;
		}

		private void HierarchyContainsDestinationNodeRecursive (Entity entity, out bool contains)
		{
			if (entity == insertionNode)
			{
				contains = true;
				return;
			}

			foreach (var child in entity.Children)
			{
				HierarchyContainsDestinationNodeRecursive(child, out contains);
				if (contains)
				{
					return;
				}
			}

			contains = false;
		}

		public void RemoveSmallWires (float smallerThanLambda)
		{
			List<Entity> pendingDelete = new List<Entity>();

			foreach (Entity entity in GetEntities())
			{
				if (entity.IsWire())
				{
					if (entity.WireLength() < smallerThanLambda)
						pendingDelete.Add(entity);
				}
			}

			if (pendingDelete.Count > 0)
			{
				suppressCountEvents = true;
				try
				{
					foreach (Entity entity in pendingDelete)
					{
						RemoveEntity(entity);
					}
				}
				finally { suppressCountEvents = false; }

				SetDestinationNode(root);
				Invalidate();
				OnEntityCountChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		private void DeleteGarbage()
		{
			// Wipe small wires (< 1 lambda)

			RemoveSmallWires(1.0F);
		}

		public void RemoveNonOrthogonalWires ()
		{
			List<Entity> pendingDelete = new List<Entity>();

			foreach (Entity entity in GetEntities())
			{
				if (entity.IsWire())
				{
					float tangent = Math.Abs(entity.Tangent());

					if (tangent < 0.015F)
						continue;
					if (tangent >= 100)
						continue;

					pendingDelete.Add(entity);
				}
			}

			if (pendingDelete.Count > 0)
			{
				suppressCountEvents = true;
				try
				{
					foreach (Entity entity in pendingDelete)
					{
						RemoveEntity(entity);
					}
				}
				finally { suppressCountEvents = false; }

				SetDestinationNode(root);
				Invalidate();
				OnEntityCountChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		public void RemoveEntity(Entity entity)
		{
			entity.parent.Children.Remove(entity);

			OnEntityRemove?.Invoke(this, entity, EventArgs.Empty);

			if (!suppressCountEvents)
				OnEntityCountChanged?.Invoke(this, EventArgs.Empty);
		}

	}
}
