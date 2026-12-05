namespace ValVssThermalControl
{
    internal static class ThermalPolicy
    {
        internal const string ValId = "57c44b372459772d2b39b8ce";
        internal const string VssId = "57838ad32459774a17445cd2";
        internal static int WeaponIndex(string templateId)
        {
            return templateId == ValId ? 0 : templateId == VssId ? 1 : -1;
        }
    }
}
