using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.HandlerSupport;

namespace RevitCliBridge.Handlers.Views
{
    /// <summary>
    /// Shared resolution and conversion plumbing for the sheet viewport
    /// commands. Handler-layer code with Revit API dependencies, so unlike
    /// the pure helpers it is not linked into the test project.
    /// </summary>
    internal static class SheetViewportHelpers
    {
        /// <summary>
        /// Resolves a sheet by element ID. Returns null with the failure
        /// reason set when the ID is unknown or not a sheet.
        /// </summary>
        internal static ViewSheet? ResolveSheet(Document doc, int sheetId, out string? reason)
        {
            reason = null;
            var sheet = doc.GetElement(ElementIdCompat.FromValue(sheetId)) as ViewSheet;
            if (sheet is null)
                reason = $"Sheet with ID {sheetId} not found.";
            return sheet;
        }

        /// <summary>
        /// The viewports placed on a sheet, as Viewport elements.
        /// </summary>
        internal static List<Viewport> GetViewports(Document doc, ViewSheet sheet)
        {
            return sheet.GetAllViewports()
                .Select(id => doc.GetElement(id))
                .OfType<Viewport>()
                .ToList();
        }

        /// <summary>
        /// Converts a sheet-space Outline to a millimeter SheetRect, dropping Z.
        /// </summary>
        internal static SheetRect ToRect(Outline outline)
        {
            return ToRect(outline.MinimumPoint, outline.MaximumPoint);
        }

        /// <summary>
        /// Converts a sheet-space corner pair to a millimeter SheetRect, dropping Z.
        /// </summary>
        internal static SheetRect ToRect(XYZ min, XYZ max)
        {
            return new SheetRect(
                min.X.FeetToMillimeter(),
                min.Y.FeetToMillimeter(),
                max.X.FeetToMillimeter(),
                max.Y.FeetToMillimeter());
        }

        /// <summary>
        /// The viewport box outline in millimeters.
        /// </summary>
        internal static SheetRect BoxRect(Viewport viewport)
        {
            return ToRect(viewport.GetBoxOutline());
        }

        /// <summary>
        /// The viewport label outline in millimeters, or null when the
        /// viewport shows no title, which its type decides, when Revit
        /// reports an outline whose minimum exceeds its maximum, or when
        /// Revit throws while it computes the label outline.
        /// <paramref name="error"/> carries the exception message in the
        /// last case, so a caller can tell a failed measurement from an
        /// absent label.
        /// </summary>
        internal static SheetRect? LabelRect(Document doc, Viewport viewport, out string? error)
        {
            error = null;
            if (!ShowsTitle(doc, viewport))
                return null;

            Outline? outline;
            try
            {
                outline = viewport.GetLabelOutline();
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex)
            {
                error = ex.Message;
                return null;
            }

            if (outline is null
                || outline.MinimumPoint.X > outline.MaximumPoint.X
                || outline.MinimumPoint.Y > outline.MaximumPoint.Y)
                return null;

            return ToRect(outline);
        }

        private static bool ShowsTitle(Document doc, Viewport viewport)
        {
            var showTitle = doc.GetElement(viewport.GetTypeId())
                ?.get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL);
            return showTitle is null || showTitle.AsInteger() != 0;
        }

        /// <summary>
        /// The rectangle JSON shape for units-contract responses: the pure
        /// helpers' millimeter rect converts back to internal units here,
        /// and the middleware rewrites the fields to the request unit.
        /// </summary>
        internal static object RectJsonToInternal(SheetRect rect)
        {
            return new
            {
                min_x = rect.MinX.MillimeterToFeet(),
                min_y = rect.MinY.MillimeterToFeet(),
                max_x = rect.MaxX.MillimeterToFeet(),
                max_y = rect.MaxY.MillimeterToFeet()
            };
        }

        /// <summary>
        /// The title block FamilyInstances owned by a sheet.
        /// </summary>
        internal static List<FamilyInstance> GetTitleBlocks(Document doc, ViewSheet sheet)
        {
            return new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>()
                .Where(tb => tb.OwnerViewId == sheet.Id)
                .ToList();
        }
    }
}
