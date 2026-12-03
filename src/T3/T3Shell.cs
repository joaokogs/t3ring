namespace Loupedeck.T3RingsPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.Json.Nodes;

    // The little slice of T3 Code's shell the actions need: projects (for their root folder and
    // default model) and the thread the user opened last (for its checkout).
    public sealed class T3Shell
    {
        public sealed record Project(String Id, String WorkspaceRoot, JsonNode DefaultModelSelection);

        public sealed record Thread(String Id, String ProjectId, String Title, String Branch, String WorktreePath, Int64 OpenedAt);

        private readonly Dictionary<String, Project> _projects;
        private readonly List<Thread> _threads;

        private T3Shell(Dictionary<String, Project> projects, List<Thread> threads)
        {
            this._projects = projects;
            this._threads = threads;
        }

        public static T3Shell Parse(JsonNode snapshot)
        {
            var projects = new Dictionary<String, Project>();
            foreach (var node in snapshot?["projects"] as JsonArray ?? new JsonArray())
            {
                var id = node?["id"]?.GetValue<String>();
                var root = node?["workspaceRoot"]?.GetValue<String>();
                if (String.IsNullOrWhiteSpace(id) || String.IsNullOrWhiteSpace(root))
                {
                    continue;
                }

                projects[id] = new Project(id, root, node["defaultModelSelection"]?.DeepClone());
            }

            var threads = new List<Thread>();
            foreach (var node in snapshot?["threads"] as JsonArray ?? new JsonArray())
            {
                if (node?["id"]?.GetValue<String>() is not String id || node?["projectId"]?.GetValue<String>() is not String projectId)
                {
                    continue;
                }

                // Subagents, side chats and workflow steps live inside their parent, never in the list.
                var lineage = node["lineage"];
                if (lineage?["relationshipToParent"]?.GetValue<String>() == "subagent"
                    || lineage?["sideChat"]?.GetValue<Boolean>() == true
                    || lineage?["workflowStep"]?.GetValue<Boolean>() == true)
                {
                    continue;
                }

                if (node["archivedAt"] is JsonNode archived && archived.GetValueKind() != System.Text.Json.JsonValueKind.Null)
                {
                    continue;
                }

                threads.Add(new Thread(
                    id,
                    projectId,
                    node["title"]?.GetValue<String>() ?? "Thread",
                    node["branch"]?.GetValue<String>(),
                    node["worktreePath"]?.GetValue<String>(),
                    OpenedAt(node)));
            }

            return new T3Shell(projects, threads);
        }

        private static Int64 OpenedAt(JsonNode thread)
        {
            // Newer servers stamp `opens.openedAt` (epoch ms) when a client opens the thread; older ones
            // only have `lastVisitedAt` (ISO).
            if (thread?["opens"]?["openedAt"]?.GetValue<Double>() is Double opened)
            {
                return (Int64)opened;
            }

            if (thread?["lastVisitedAt"]?.GetValue<String>() is String visited && DateTimeOffset.TryParse(visited, out var at))
            {
                return at.ToUnixTimeMilliseconds();
            }

            if (thread?["updatedAt"]?.GetValue<String>() is String updated && DateTimeOffset.TryParse(updated, out var updatedAt))
            {
                return updatedAt.ToUnixTimeMilliseconds();
            }

            return 0;
        }

        public Project ProjectOf(String projectId) => projectId != null && this._projects.TryGetValue(projectId, out var project) ? project : null;

        public Thread Selected() => this._threads.Count == 0 ? null : this._threads.MaxBy(thread => thread.OpenedAt);

        public IEnumerable<Project> Projects => this._projects.Values;
    }
}

