using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using System;
using System.Collections.Generic;

namespace RevitCliBridge.Handlers
{
    /// <summary>
    /// Base class for all bridge command handlers.
    /// Handles the UIApplication cast from the object parameter.
    /// Provides safe defaults for <see cref="IBridgeCommand"/> metadata properties
    /// so existing handlers remain compatible without changes.
    /// </summary>
    public abstract class BridgeCommandBase : IBridgeCommand, IResponseFieldKinds, IDocumentRequirement
    {
        public abstract string CommandName { get; }

        /// <summary>
        /// Command version tag. Defaults to "v1"; override to "v2" etc. when
        /// introducing a breaking change under the same command name. The
        /// router registers handlers as <c>{CommandName}@{Version}</c> and
        /// resolves <c>command@v2</c> requests to the pinned version.
        /// </summary>
        public virtual string Version => "v1";

        /// <summary>
        /// Command description. Subclasses can override to provide a specific description
        /// for the schema discovery endpoint.
        /// </summary>
        public virtual string Description => string.Empty;

        /// <summary>
        /// Command category (e.g. "Create", "Query", "System").
        /// </summary>
        public virtual string Category => "General";

        /// <summary>
        /// Parameter schema describing the expected input parameters.
        /// Subclasses can override to provide parameter metadata for Agent auto-discovery.
        /// </summary>
        public virtual CommandParamSchema[] Parameters => Array.Empty<CommandParamSchema>();

        /// <summary>
        /// Command aliases (e.g. "wall_create" -> "create_wall").
        /// </summary>
        public virtual string[] Aliases => Array.Empty<string>();

        /// <summary>
        /// Whether --dry-run mode is supported (auto-rollback transaction).
        /// Read-only commands should return false.
        /// </summary>
        public virtual bool SupportsDryRun => false;

        /// <summary>
        /// Example invocations for this command. Override to provide usage examples
        /// that help agents construct valid requests.
        /// </summary>
        public virtual string[] Examples => Array.Empty<string>();

        /// <summary>
        /// Response field names mapped to their unit kinds, such as
        /// ["diameter"] = "length". The units middleware rewrites these
        /// fields from internal units to the request units and stamps the
        /// units echo. Handlers serialize internal-unit doubles and stay
        /// unit-blind. Empty by default, so a handler that declares nothing
        /// keeps the canonical units in its response.
        /// </summary>
        public virtual IReadOnlyDictionary<string, string> ResponseFieldKinds => EmptyFieldKinds;

        private static readonly IReadOnlyDictionary<string, string> EmptyFieldKinds =
            new Dictionary<string, string>();

        /// <summary>
        /// Whether the command cannot run without an active document. The
        /// router refuses with "No active document." in its document phase
        /// before the destructive gate asks anyone.
        /// </summary>
        public virtual bool RequiresDocument => false;

        public string Handle(object uiApplication, QueuedCommand cmd)
        {
            if (uiApplication is not UIApplication app)
                return CommandResponse.Error(cmd.TaskId,
                    $"Invalid UIApplication parameter: expected UIApplication, got {(uiApplication == null ? "null" : uiApplication.GetType().Name)}").ToJson();

            try
            {
                return Execute(app, cmd);
            }
            catch (Autodesk.Revit.Exceptions.ArgumentsInconsistentException ex)
            {
                return CommandResponse.Error(cmd.TaskId, ex.Message).ToJson();
            }
            catch (ParameterTypeException ex)
            {
                return CommandResponse.Error(cmd.TaskId, ex.Message).ToJson();
            }
        }

        /// <summary>
        /// Convenience binder for handlers that declare a parameter POCO
        /// annotated with <see cref="ParamAttribute"/>. Returns null and
        /// produces an error response (suitable for direct return from
        /// <see cref="Execute(UIApplication, QueuedCommand)"/>) when binding
        /// fails — so callers can write:
        /// <code>
        /// var p = TryBind&lt;CreateWallParams&gt;(cmd, out var error);
        /// if (p is null) return error!;
        /// </code>
        /// </summary>
        protected T? TryBind<T>(QueuedCommand cmd, out string? errorJson) where T : new()
        {
            try
            {
                errorJson = null;
                return ParameterBinder.Bind<T>(cmd.Parameters);
            }
            catch (MissingParameterException ex)
            {
                errorJson = CommandResponse.Error(cmd.TaskId, ex.Message).ToJson();
                return default;
            }
            catch (ParameterTypeException ex)
            {
                errorJson = CommandResponse.Error(cmd.TaskId, ex.Message).ToJson();
                return default;
            }
        }

        protected abstract string Execute(UIApplication app, QueuedCommand cmd);
    }

    /// <summary>
    /// Base class for command handlers that require an active document.
    /// Parameter parsing boilerplate; the document check itself runs in the
    /// router's document phase, so a document-dependent refusal is
    /// not_started and never reaches a person.
    /// </summary>
    public abstract class DocumentCommandBase : BridgeCommandBase
    {
        public override bool RequiresDocument => true;

        protected sealed override string Execute(UIApplication app, QueuedCommand cmd)
        {
            var doc = app.ActiveUIDocument?.Document;
            var parameters = cmd.Parameters as Dictionary<string, object> ?? new Dictionary<string, object>();
            return Execute(app, doc!, parameters, cmd);
        }

        protected abstract string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd);
    }
}
