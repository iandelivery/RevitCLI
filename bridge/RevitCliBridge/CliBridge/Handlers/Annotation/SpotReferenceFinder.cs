using System.Linq;
using Autodesk.Revit.DB;

namespace RevitCliBridge.Handlers.Annotation
{
    internal static class SpotReferenceFinder
    {
        internal static ElementId? ResolveViewFamilyTypeId(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .Where(t => t.ViewFamily == ViewFamily.ThreeDimensional)
                .Select(t => t.Id)
                .FirstOrDefault();
        }

        internal static bool TryFindTopFace(
            Document doc, Element element, View3D view3d, XYZ? horizontalHint,
            out Reference reference, out XYZ hitPoint, out string error)
        {
            reference = null!;
            hitPoint = null!;
            error = string.Empty;

            XYZ start;
            if (horizontalHint is not null)
            {
                start = new XYZ(horizontalHint.X, horizontalHint.Y, horizontalHint.Z + 10);
            }
            else
            {
                var box = element.get_BoundingBox(view3d);
                if (box is null)
                {
                    error = $"No face of element {ElementIdCompat.ValueOf(element.Id)} was hit from above. Element has no bounding box and no x/y hint was given.";
                    return false;
                }
                var center = (box.Min + box.Max) / 2;
                start = new XYZ(center.X, center.Y, box.Max.Z + 10);
            }

            var intersector = new ReferenceIntersector(view3d);
            var hit = intersector.Find(start, XYZ.BasisZ.Negate())
                .Cast<ReferenceWithContext>()
                .Where(h => h.GetReference().ElementId == element.Id)
                .OrderBy(h => h.Proximity)
                .FirstOrDefault();
            if (hit is null)
            {
                error = $"No face of element {ElementIdCompat.ValueOf(element.Id)} was hit from above at ({start.X}, {start.Y}).";
                return false;
            }

            hitPoint = start + XYZ.BasisZ.Negate() * hit.Proximity;
            reference = hit.GetReference();
            return true;
        }
    }
}
