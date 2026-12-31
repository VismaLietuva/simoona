namespace Shrooms.Contracts.Enums
{
    // Parental time off under the Lithuanian Labour Code (DK art. 138); no row means not entitled.
    public enum ParentalEntitlementType
    {
        DayPerQuarter = 1,
        DayPerMonth = 2,
        TwoDaysPerMonth = 3,
        Hours8PerQuarter = 4,
        Hours2PerWeek = 5,
        Hours4PerWeek = 6
    }
}
