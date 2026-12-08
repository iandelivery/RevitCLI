using RevitCliBridge.Units;

namespace RevitCliBridge
{
    /// <summary>
    /// Length-only convenience pair over <see cref="UnitContracts"/>. For any
    /// other kind (area, volume, angle) call <see cref="UnitContracts.FromInternal"/>
    /// or <see cref="UnitContracts.ToInternal"/> directly instead of adding a
    /// per-unit wrapper here.
    /// </summary>
    internal static class ConversionUtilities
    {
        /// <summary>
        /// Feet to millimeters. Output-side conversion: rounds to the
        /// units-contract precision (three decimals) through
        /// <see cref="UnitContracts"/>, which kills conversion noise such as
        /// 832.4999999998686. The factors are exact definitions, so no Revit
        /// version branch is needed.
        /// </summary>
        public static double FeetToMillimeter(this double feet)
        {
            return UnitContracts.FromInternal(UnitKinds.Length, "mm", feet);
        }

        /// <summary>
        /// Millimeters to feet. Input-side conversion: never rounds.
        /// </summary>
        public static double MillimeterToFeet(this double millimeter)
        {
            return UnitContracts.ToInternal(UnitKinds.Length, "mm", millimeter);
        }
    }
}
