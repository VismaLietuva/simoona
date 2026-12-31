namespace Shrooms.Contracts.Constants
{
    public static class ErrorCodes
    {
        // General
        public const int DuplicatesIntolerable = 600;
        public const int UserNotFound = 601;
        public const int ContentDoesNotExist = 602;
        public const int ConcurrencyError = 603;
        public const int InvalidOrganization = 604;

        // Books, 1**
        public const string BookNotFoundByExternalProviderCode = "100";
        public const string BookAlreadyExistsCode = "101";
        public const string BoolAllQuantitiesAreZeroCode = "102";

        // Kudos, 3**
        public const int CanNotSendKudosToSelf = 302;
        public const int KudosTypeNotFound = 303;
        public const int InsufficientKudos = 304;
        public const int SenderReceiverCannotAcceptRejectKudos = 305;
        public const int KudosAlreadyApproved = 306;
        public const int KudosTypeAlreadyDisabled = 307;
        public const int KudosTypeNameAlreadyExists = 308;
        public const int KudosTypeValueNotWhole = 309;
        public const int KudosCalculatorSettingsInvalid = 310;

        // Wall, 4**
        public const int WallPostNotFoundCode = 402;
        public const int WallNotFound = 404;
        public const int WallNameAlreadyExists = 405;
        public const int WallModeratorCanNotLeave = 406;
        public const int WallCannotLeaveMain = 407;
        public const int WallWidgetPreferencesInvalid = 408;

        // Post, 5**
        public const int UserIsNotAMemberOfWall = 501;
        public const int ScheduledPostTimeInPast = 502;
        public const int ScheduledPostContentInvalid = 503;
        public const int ReactionEmojiInvalid = 504;

        // Know Your Speaker, 8**
        public const int GameAlreadyFinished = 801;

        // User settings. Culture, 9**
        public const int CultureUnsupported = 900;
        public const int TimezoneUnsupported = 901;
        public const int SidebarFavoritesInvalid = 902;
        public const int UiPreferencesInvalid = 903;

        // Project, 11**
        public const int CantRemoveProjectOwner = 1100;

        // Organization, 12**
        public const int UserIsNotAManager = 1200;

        // Badges, 13**
        public const int BadgeTypeNotFound = 1300;
        public const int BadgeCategoryNotFound = 1301;
        public const int BadgeToKudosRelationshipNotFound = 1302;

        // Filter presets, 14**
        public const int InvalidType = 1400;
        public const int FilterNotFound = 1403;
        public const int FilterPresetContainsMoreThanOneDefaultPreset = 1404;

        // Blacklist, 15**
        public const int BlacklistEntryNotFound = 1500;
        public const int InvalidPermissionForBlacklistHistory = 1501;

        // Service requests, 16**
        public const int InvalidCategoryChange = 1600;

        // Groups, 17**
        public const int GroupNotFound = 1700;
        public const int GroupTypeNotFound = 1701;
        public const int GroupNameAlreadyExists = 1702;
        public const int GroupEditNotAllowed = 1703;
        public const int GroupTypeNameAlreadyExists = 1704;
        public const int GroupTypeHasGroups = 1706;
        public const int GroupFieldNotAllowedByType = 1707;
        public const int GroupEndDateBeforeStartDate = 1709;
        public const int GroupCreationNotAllowed = 1712;
        public const int GroupApprovalAnswersRequired = 1713;
        public const int GroupDeleteNotAllowed = 1714;
        public const int GroupMemberCannotBeRemoved = 1715;
        public const int GroupInvalidKudosPeriod = 1716;
        public const int GroupMembershipOverlaps = 1717;

        // Custom emoji, 18**
        public const int InvalidCustomEmojiName = 1800;
        public const int InvalidCustomEmojiImage = 1801;
        public const int CustomEmojiImageTooLarge = 1802;

        // Vacations, 19**
        public const int VacationTypeRequired = 1900;
        public const int VacationDatesRequired = 1901;
        public const int VacationWrongPeriod = 1902;
        public const int VacationStartInPast = 1903;
        public const int VacationTooFarAhead = 1904;
        public const int VacationNoWorkingDays = 1905;
        public const int VacationOverlap = 1906;
        public const int VacationNoteTooLong = 1907;
        public const int VacationNotFound = 1908;
        public const int VacationNotEditable = 1909;
        public const int VacationNotCancellable = 1910;
        public const int VacationNotReviewable = 1911;
        public const int VacationReasonTooShort = 1912;
        public const int VacationNotAuthorized = 1913;
        public const int VacationOrderEmpty = 1914;
        public const int VacationOrderNotFound = 1915;
        public const int VacationImportDateRequired = 1916;
        public const int VacationImportUnreadable = 1917;
        public const int VacationOrderRaceLost = 1918;
        public const int VacationArchiveTooLarge = 1919;
        public const int VacationParentalNotEntitled = 1920;
        public const int VacationParentalLimit = 1921;
        public const int VacationParentalHoursOnly = 1922;
        public const int VacationParentalTypeInvalid = 1923;

        // Video library, 20**
        public const int VideoLinkInvalid = 2000;
        public const int VideoRecordedInFuture = 2001;
        public const int VideoMaterialLinkInvalid = 2002;
        public const int VideoMaterialsTooMany = 2003;

        // Time registration, 21**
        public const int TimeRegistrationNotFound = 2100;
        public const int TimeRegistrationInvalid = 2101;
        public const int TimeRegistrationDuplicate = 2102;
        public const int TimeRegistrationNotEditable = 2103;
        public const int TimeRegistrationLocked = 2104;
        public const int TimeRegistrationWrongStatus = 2105;
        public const int TimeRegistrationInUse = 2106;

        // Personal access tokens, 22**
        public const int McpAccessNotGranted = 2200;
        public const int PersonalAccessTokenLimitReached = 2201;
        public const int PersonalAccessTokenInvalidExpiry = 2202;
        public const int PersonalAccessTokenNotFound = 2203;
        public const int PersonalAccessTokenNotAllowed = 2204;
        public const int PersonalAccessTokenWhileImpersonating = 2205;
        public const int PersonalAccessTokenSessionOutdated = 2206;

        // Inventory, 23**
        public const int InventoryNotFound = 2300;
        public const int InventoryInvalid = 2301;
        public const int InventoryDuplicate = 2302;
        public const int InventoryInUse = 2303;
        public const int InventoryNotAssignable = 2304;
        public const int InventoryChanged = 2305;
        public const int InventoryTagTaken = 2306;
        public const int InventorySerialTaken = 2307;
    }
}
