namespace Simoona.Mcp.Access;

/// <summary>
/// Simoona permission names, copied from Shrooms.Contracts.Constants.BasicPermissions and
/// AdministrationPermissions (Simoona.Mcp.Tests checks they still match). Use these in [RequiresPermission].
/// </summary>
public static class Permissions
{
    public static class Basic
    {
        public const string ExternalLink = "EXTERNALLINK_BASIC";

        public const string Birthday = "BIRTHDAYS_BASIC";

        public const string Book = "BOOK_BASIC";

        public const string Committees = "COMMITTEES_BASIC";

        public const string Groups = "GROUPS_BASIC";

        public const string ApplicationUser = "APPLICATIONUSER_BASIC";

        public const string OrganizationalStructure = "ORGANIZATIONALSTRUCTURE_BASIC";

        public const string EmployeeList = "EMPLOYEELIST_BASIC";

        public const string ServiceRequest = "SERVICEREQUESTS_BASIC";

        public const string Kudos = "KUDOS_BASIC";

        public const string Certificate = "CERTIFICATE_BASIC";

        public const string Comment = "COMMENT_BASIC";

        public const string Exam = "EXAM_BASIC";

        public const string Localization = "LOCALIZATION_BASIC";

        public const string Skill = "SKILL_BASIC";

        public const string Vacation = "VACATIONS_BASIC";

        public const string Post = "POST_BASIC";

        public const string Support = "SUPPORT_BASIC";

        public const string Like = "LIKE_BASIC";

        public const string Organization = "ORGANIZATION_BASIC";

        public const string QualificationLevel = "QUALIFICATIONLEVEL_BASIC";

        public const string Project = "PROJECT_BASIC";

        public const string Picture = "PICTURE_BASIC";

        public const string Room = "ROOM_BASIC";

        public const string Floor = "FLOOR_BASIC";

        public const string Map = "MAP_BASIC";

        public const string Office = "OFFICE_BASIC";

        public const string OfficeUsers = "OFFICEUSERS_BASIC";

        public const string KudosBasket = "KUDOSBASKET_BASIC";

        public const string Wall = "WALL_BASIC";

        public const string Event = "EVENT_BASIC";

        public const string EventUsers = "EVENTUSERS_BASIC";

        public const string Blacklist = "BLACKLIST_BASIC";

        public const string Lottery = "LOTTERY_BASIC";

        public const string CustomEmoji = "CUSTOMEMOJI_BASIC";

        public const string VideoLibrary = "VIDEOLIBRARY_BASIC";

        public const string TimeRegistration = "TIMEREGISTRATION_BASIC";

        public const string Poll = "POLL_BASIC";

        public const string Inventory = "INVENTORY_BASIC";
    }

    public static class Admin
    {
        public const string Event = "EVENT_ADMINISTRATION";

        public const string Job = "JOB_ADMINISTRATION";

        public const string ApplicationUser = "APPLICATIONUSER_ADMINISTRATION";

        public const string Kudos = "KUDOS_ADMINISTRATION";

        public const string KudosShop = "KUDOSSHOP_ADMINISTRATION";

        public const string KudosBasket = "KUDOSBASKET_ADMINISTRATION";

        public const string Post = "POST_ADMINISTRATION";

        public const string ExternalLink = "EXTERNALLINK_ADMINISTRATION";

        public const string Birthdays = "BIRTHDAYS_ADMINISTRATION";

        public const string Book = "BOOK_ADMINISTRATION";

        public const string Committees = "COMMITTEES_ADMINISTRATION";

        public const string Groups = "GROUPS_ADMINISTRATION";

        public const string ServiceRequest = "SERVICEREQUESTS_ADMINISTRATION";

        public const string Certificate = "CERTIFICATE_ADMINISTRATION";

        public const string Vacation = "VACATIONS_ADMINISTRATION";

        public const string Organization = "ORGANIZATION_ADMINISTRATION";

        public const string Role = "ROLES_ADMINISTRATION";

        public const string QualificationLevel = "QUALIFICATIONLEVEL_ADMINISTRATION";

        public const string Room = "ROOM_ADMINISTRATION";

        public const string Floor = "FLOOR_ADMINISTRATION";

        public const string Office = "OFFICE_ADMINISTRATION";

        public const string RoomType = "ROOMTYPE_ADMINISTRATION";

        public const string Project = "PROJECT_ADMINISTRATION";

        public const string Monitor = "MONITOR_ADMINISTRATION";

        public const string Wall = "WALL_ADMINISTRATION";

        public const string Lottery = "LOTTERY_ADMINISTRATION";

        public const string Blacklist = "BLACKLIST_ADMINISTRATION";

        public const string CustomEmoji = "CUSTOMEMOJI_ADMINISTRATION";

        public const string VideoLibrary = "VIDEOLIBRARY_ADMINISTRATION";

        public const string TimeRegistration = "TIMEREGISTRATION_ADMINISTRATION";

        public const string Poll = "POLL_ADMINISTRATION";

        public const string Inventory = "INVENTORY_ADMINISTRATION";

        public const string Administration = "ADMINISTRATION_ADMINISTRATION";

        public const string Account = "ACCOUNT_ADMINISTRATION";
    }
}
