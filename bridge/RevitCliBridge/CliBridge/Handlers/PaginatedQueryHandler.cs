using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Models;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge.Handlers
{
    /// <summary>
    /// Template-method base for query handlers that return potentially large
    /// element collections. Centralizes ordering and pagination mechanics
    /// (ordering by the key each row declares, limit/offset parsing,
    /// Skip/Take, has_more detection, the response envelope) so individual
    /// handlers only declare their filtering/projection logic.
    ///
    /// Subclasses must:
    /// 1. Override <see cref="QuerySource"/> to return a filtered, projected
    ///    sequence of key/row pairs built with <see cref="Row"/>. The base
    ///    class orders the pairs by key, so the key must be stable across
    ///    calls, such as the element id.
    /// 2. Override <see cref="BaseParameters"/> to declare handler-specific
    ///    parameters (limit/offset are injected automatically).
    /// 3. Optionally override <see cref="ItemsProperty"/>,
    ///    <see cref="SuccessMessage"/>, or <see cref="MergeExtraFields"/>.
    /// </summary>
    public abstract class PaginatedQueryHandler<TItem> : DocumentCommandBase
    {
        /// <summary>
        /// JSON property name for the items array in the response envelope.
        /// Defaults to "items"; override for domain-specific names ("elements",
        /// "types", "symbols", …).
        /// </summary>
        protected virtual string ItemsProperty => "items";

        /// <summary>
        /// Handler-specific parameters (limit/offset are appended automatically).
        /// </summary>
        protected abstract CommandParamSchema[] BaseParameters { get; }

        /// <summary>
        /// Page size used when the caller omits <c>limit</c>.
        /// </summary>
        protected virtual int DefaultLimit => PagedResultBuilder.DefaultLimit;

        /// <summary>
        /// Largest page size the caller may ask for. A larger <c>limit</c> is
        /// an error.
        /// </summary>
        protected virtual int MaxLimit => PagedResultBuilder.MaxLimit;

        private static long PageBudgetBytes => CliBridgeConfigLoader.Config.MaxPageSizeBytes;

        /// <summary>
        /// Final <see cref="Parameters"/> schema: BaseParameters + limit + offset.
        /// Sealed so subclasses can't accidentally drop the paging params.
        /// </summary>
        public sealed override CommandParamSchema[] Parameters
        {
            get
            {
                var baseParams = BaseParameters;
                var paging = PagedResultBuilder.PagingParameters(DefaultLimit, MaxLimit, PageBudgetBytes);
                var result = new CommandParamSchema[baseParams.Length + paging.Length];
                for (var i = 0; i < baseParams.Length; i++)
                    result[i] = baseParams[i];
                for (var i = 0; i < paging.Length; i++)
                    result[baseParams.Length + i] = paging[i];
                return result;
            }
        }

        /// <summary>
        /// Returns the filtered and projected source sequence, one
        /// <see cref="Row"/> pair per result. The base class orders the pairs
        /// by key, then applies Skip/Take and has_more detection. The key
        /// must be stable across calls for correct pagination.
        /// </summary>
        protected abstract IEnumerable<(long Key, TItem Row)> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters);

        /// <summary>
        /// Pairs a row with the key the base class orders by. The key must
        /// be stable across calls and come from the row's own data, such as
        /// its element id. A row identified by two ids packs the first into
        /// the high 32 bits of a long and the second into the low 32.
        /// </summary>
        protected static (long Key, TItem Row) Row(long key, TItem row) => (key, row);

        /// <summary>
        /// Hook for subclasses to inject extra envelope fields (e.g.
        /// search_elements echoes the filter criteria). Default: no-op.
        /// <paramref name="allRows"/> holds every row the query matched,
        /// before the page was cut.
        /// </summary>
        protected virtual void MergeExtraFields(Dictionary<string, object> result,
            IReadOnlyList<TItem> allRows, Dictionary<string, object> parameters) { }

        /// <summary>
        /// Pre-query validation hook. Return an error message to short-circuit
        /// with an error response, or null to proceed. Default: no validation.
        /// Runs after the paging parameters are checked.
        /// </summary>
        protected virtual string? Validate(Dictionary<string, object> parameters) => null;

        /// <summary>
        /// Hook for handlers that must inspect the resolved document before
        /// querying (view guards, symbol lookups). Return a complete response
        /// JSON to short-circuit — full responses, not bare messages, so a
        /// structured payload such as the view-guard <c>rejection</c> object
        /// survives — or null to proceed. Runs after the document is resolved
        /// and receives the queued command so refusal responses keep the
        /// caller's task id. Default: no check.
        /// </summary>
        protected virtual string? PreQuery(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd) => null;

        /// <summary>
        /// Success message shown to the caller. Default includes the item count.
        /// </summary>
        protected virtual string SuccessMessage(int count) => $"Retrieved {count} items.";

        /// <summary>
        /// Success message built from the finished envelope, after
        /// <see cref="MergeExtraFields"/> ran. <paramref name="count"/> is
        /// the page size. Default delegates to <see cref="SuccessMessage(int)"/>.
        /// </summary>
        protected virtual string SuccessMessage(Dictionary<string, object> result, int count) => SuccessMessage(count);

        protected sealed override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var (pagingError, limit, offset) = PagedResultBuilder.GetPagingParams(parameters, DefaultLimit, MaxLimit);
            if (pagingError is not null)
                return CommandResponse.Error(cmd.TaskId, pagingError).ToJson();

            var error = Validate(parameters);
            if (error is not null)
                return CommandResponse.Error(cmd.TaskId, error).ToJson();

            var preQuery = PreQuery(app, doc, parameters, cmd);
            if (preQuery is not null)
                return preQuery;

            var allRows = QuerySource(app, doc, parameters).OrderBy(r => r.Key).Select(r => r.Row).ToList();
            var paged = PagedResultBuilder.Slice(allRows, limit, offset);
            PagedResultBuilder.TrimToByteBudget(paged, PageBudgetBytes);

            var result = PagedResultBuilder.ToEnvelope(paged, ItemsProperty);
            MergeExtraFields(result, allRows, parameters);

            return CommandResponse.Success(cmd.TaskId, result, SuccessMessage(result, paged.Count)).ToJson();
        }
    }
}
