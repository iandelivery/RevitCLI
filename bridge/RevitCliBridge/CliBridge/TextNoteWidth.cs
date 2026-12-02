namespace RevitCliBridge
{
    public static class TextNoteWidth
    {
        public const double MmPerFoot = 304.8;

        public static double ToFeet(double mm) => mm / MmPerFoot;

        public static double ToMm(double feet) => feet * MmPerFoot;

        public static bool IsWithinLimits(double mm, double minFeet, double maxFeet)
        {
            var feet = ToFeet(mm);
            return feet >= minFeet && feet <= maxFeet;
        }
    }
}
