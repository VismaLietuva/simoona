using Microsoft.EntityFrameworkCore;
﻿using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Resources;
using System.Threading;
using System.Threading.Tasks;
using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Kudos;
using Shrooms.Contracts.DataTransferObjects.Models;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Domain.Services.Wall.Likes;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Domain.Helpers;
using Shrooms.Domain.Services.Email.Kudos;
using Shrooms.Domain.Services.FilterPresets;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.ServiceValidators.Validators.Kudos;
using Shrooms.Resources;

namespace Shrooms.Domain.Services.Kudos
{
    public class KudosService : IKudosService
    {
        private const int LastPage = 1;
        private const int TabOne = 1;
        private const int TabTwo = 2;

        // Keeps the combined query far below SQL Server's limit of 2,100 parameters.
        private const int ProfilesPerQuery = 50;

        private static readonly SemaphoreSlim _kudosLogLikeLock = new SemaphoreSlim(1, 1);

        private readonly IUnitOfWork2 _uow;
        private readonly IMapper _mapper;
        private readonly IPermissionService _permissionService;
        private readonly IKudosServiceValidator _kudosServiceValidator;
        private readonly IFilterPresetService _filterPresetService;
        private readonly IAsyncRunner _asyncRunner;
        private readonly DbSet<KudosLog> _kudosLogsDbSet;
        private readonly DbSet<KudosType> _kudosTypesDbSet;
        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<ServiceRequest> _serviceRequestsDbSet;
        private readonly IRepository<KudosLog> _kudosLogRepository;
        private readonly IRepository<ApplicationUser> _applicationUserRepository;
        private readonly IApplicationSettings _settings;
        private readonly ILikeToggleService _likeToggleService;

        private Expression<Func<KudosType, bool>> _excludeNecessaryKudosTypes = x => x.Type != KudosTypeEnum.Send &&
                                                                                     x.Type != KudosTypeEnum.Minus &&
                                                                                     x.Type != KudosTypeEnum.Other &&
                                                                                     x.Type != KudosTypeEnum.Welcome &&
                                                                                     x.Type != KudosTypeEnum.Refund;

        private readonly ResourceManager _resourceManager;

        public KudosService(
            IUnitOfWork2 uow,
            IUnitOfWork unitOfWork,
            IMapper mapper,
            IPermissionService permissionService,
            IKudosServiceValidator kudosServiceValidator,
            IAsyncRunner asyncRunner,
            IFilterPresetService filterPresetService,
            IApplicationSettings settings,
            ILikeToggleService likeToggleService)
        {
            _uow = uow;
            _likeToggleService = likeToggleService;
            _mapper = mapper;
            _permissionService = permissionService;
            _kudosServiceValidator = kudosServiceValidator;
            _asyncRunner = asyncRunner;
            _filterPresetService = filterPresetService;
            _settings = settings;
            _kudosLogsDbSet = uow.GetDbSet<KudosLog>();
            _kudosTypesDbSet = uow.GetDbSet<KudosType>();
            _usersDbSet = uow.GetDbSet<ApplicationUser>();
            _serviceRequestsDbSet = uow.GetDbSet<ServiceRequest>();
            _kudosLogRepository = unitOfWork.GetRepository<KudosLog>();
            _applicationUserRepository = unitOfWork.GetRepository<ApplicationUser>();

            _resourceManager = new ResourceManager("Shrooms.Resources.Models.Kudos.Kudos", typeof(ResourceUtilities).Assembly);
        }

        public async Task CreateKudosTypeAsync(NewKudosTypeDto dto)
        {
            await ValidateKudosTypeNameIsUniqueAsync(dto.Name);

            var newType = new KudosType
            {
                Name = dto.Name,
                Value = dto.Multiplier,
                Type = KudosTypeEnum.Ordinary,
                Description = dto.Description,
                IsActive = dto.IsActive
            };

            _kudosTypesDbSet.Add(newType);

            await _uow.SaveChangesAsync(dto.UserId);
        }

        public async Task UpdateKudosTypeAsync(KudosTypeDto dto)
        {
            var type = await _kudosTypesDbSet
                .FirstOrDefaultAsync(t => t.Id == dto.Id);

            if (type == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Type not found");
            }

            if (type.Type == KudosTypeEnum.Ordinary)
            {
                if (dto.Value != decimal.Truncate(dto.Value))
                {
                    throw new ValidationException(ErrorCodes.KudosTypeValueNotWhole, "Kudos type value must be a whole number");
                }

                await ValidateKudosTypeNameIsUniqueAsync(dto.Name, dto.Id);

                type.Name = dto.Name;
                type.Value = dto.Value;
                type.Description = dto.Description;
            }

            type.IsActive = dto.IsActive;

            await _uow.SaveChangesAsync(dto.UserId);
        }

        public async Task RemoveKudosTypeAsync(int id, UserAndOrganizationDto userOrg)
        {
            var type = await _kudosTypesDbSet
                .Where(_excludeNecessaryKudosTypes)
                .FirstOrDefaultAsync(t => t.Id == id);

            if (type == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Type not found");
            }

            var typeId = type.Id;

            _kudosTypesDbSet.Remove(type);

            await _uow.SaveChangesAsync(userOrg.UserId);

            await _filterPresetService.RemoveDeletedTypeFromPresetsAsync(typeId.ToString(), FilterType.Kudos, default);
        }

        public async Task<KudosTypeDto> GetSendKudosTypeAsync(UserAndOrganizationDto userOrg)
        {
            var sendType = (await _kudosTypesDbSet.Where(x => x.Type == KudosTypeEnum.Send).ToListAsync())
                .Select(MapKudosTypesToDto).FirstOrDefault();

            if (sendType == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Types not found");
            }

            return sendType;
        }

        public async Task<KudosTypeDto> GetKudosTypeAsync(int id, UserAndOrganizationDto userOrg)
        {
            var type = await _kudosTypesDbSet
                .Where(t => t.Id == id)
                .Select(t => new KudosTypeDto
                {
                    Id = t.Id,
                    Name = t.Name,
                    Value = t.Value,
                    Description = t.Description,
                    IsActive = t.IsActive,
                    Type = t.Type
                })
                .FirstOrDefaultAsync();

            if (type == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Type not found");
            }

            return type;
        }

        public async Task<KudosLogsEntriesDto<MainKudosLogDto>> GetKudosLogsAsync(KudosLogsFilterDto options)
        {
            var kudosLogsQueryBeforeSort = _kudosLogsDbSet
                .Include(log => log.Employee)
                .Where(log => log.OrganizationId == options.OrganizationId && log.KudosBasketId == null)
                .Where(KudosServiceHelper.StatusFilter(options.Status))
                .Where(KudosServiceHelper.UserFilter(options.SearchUserId))
                .Where(KudosServiceHelper.TypeFilter(options.FilteringType))
                .SelectMany(log => _usersDbSet.Where(user => user.Id == log.CreatedBy).DefaultIfEmpty(), KudosServiceHelper.MapKudosLogsToDto());

            var kudosLogsQuery = SafeQuery.OrderBy(
                kudosLogsQueryBeforeSort.AsQueryable(), 
                string.Concat(options.SortBy, " ", options.SortOrder, ", Id ", options.SortOrder));

            var logsTotalCount = await kudosLogsQuery.CountAsync();

            var entriesCountToSkip = EntriesCountToSkip(options.Page);
            var kudosLogs = await kudosLogsQuery
                .Skip(entriesCountToSkip)
                .Take(BusinessLayerConstants.MaxKudosLogsPerPage)
                .ToListAsync();

            var culture = await GetUserCultureAsync(options.UserId);

            if (culture != null)
            {
                foreach (var kudosLog in kudosLogs)
                {
                    if (IsTranslatableKudosType(kudosLog.Type.Type))
                    {
                        kudosLog.Type.Name = TranslateKudos("KudosType" + kudosLog.Type.Name, culture);
                    }
                }
            }

            return new KudosLogsEntriesDto<MainKudosLogDto>
            {
                KudosLogs = kudosLogs,
                TotalKudosCount = logsTotalCount
            };
        }

        public async Task<KudosLogsEntriesDto<KudosUserLogDto>> GetUserKudosLogsAsync(string userId, int page, int organizationId, bool canViewHiddenComments, IReadOnlyCollection<string> filteringTypes = null)
        {
            await ValidateUserAsync(organizationId, userId);

            var typeNames = filteringTypes?
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .ToArray();

            var filteredLogs = typeNames == null || typeNames.Length == 0
                ? _kudosLogsDbSet
                : _kudosLogsDbSet.Where(log => typeNames.Contains(log.KudosTypeName));

            var userLogsQuery = (from kudLog in filteredLogs
                                 where kudLog.EmployeeId == userId && kudLog.OrganizationId == organizationId
                                 from usr in _usersDbSet.Where(u => u.Id == kudLog.CreatedBy).DefaultIfEmpty()
                                 from sentToUsr in _usersDbSet.Where(u => u.Id == kudLog.SentToId).DefaultIfEmpty()
                                 select new KudosUserLogDto
                                 {
                                     Comment = kudLog.Comments,
                                     IsCommentHidden = kudLog.IsCommentHidden,
                                     Created = kudLog.Created,
                                     Id = kudLog.Id,
                                     Multiplier = kudLog.MultiplyBy,
                                     Points = kudLog.Points,
                                     Type = new KudosLogTypeDto
                                     {
                                         Name = kudLog.KudosTypeName,
                                         Value = kudLog.KudosTypeValue,
                                         Type = kudLog.KudosSystemType
                                     },
                                     Status = kudLog.Status.ToString(),
                                     Sender = new KudosLogUserDto
                                     {
                                         FullName = usr == null ? string.Empty : usr.FirstName + " " + usr.LastName,
                                         Id = usr == null ? string.Empty : kudLog.CreatedBy,
                                         PictureId = usr == null ? null : usr.PictureId
                                     },
                                     SentTo = new KudosLogUserDto
                                     {
                                         FullName = sentToUsr == null ? string.Empty : sentToUsr.FirstName + " " + sentToUsr.LastName,
                                         Id = sentToUsr == null ? string.Empty : kudLog.SentToId,
                                         PictureId = sentToUsr == null ? null : sentToUsr.PictureId
                                     },
                                     PictureId = kudLog.PictureId,
                                     KudosBasketId = kudLog.KudosBasketId
                                 }).OrderByDescending(o => o.Created).ThenByDescending(o => o.Id);

            var logCount = await userLogsQuery.CountAsync();

            var entriesCountToSkip = EntriesCountToSkip(page);
            var userLogs = await userLogsQuery
                .Skip(entriesCountToSkip)
                .Take(BusinessLayerConstants.MaxKudosLogsPerPage)
                .ToListAsync();

            var logIds = userLogs.Select(log => log.Id).ToList();
            var likesByLogId = logIds.Count == 0
                ? new Dictionary<int, LikesCollection>()
                : await _kudosLogsDbSet
                    .AsNoTracking()
                    .Where(log => logIds.Contains(log.Id) && log.OrganizationId == organizationId)
                    .ToDictionaryAsync(log => log.Id, log => log.Likes);

            var likersById = await GetLikersByIdAsync(likesByLogId.Values);

            foreach (var userLog in userLogs)
            {
                userLog.Likes = MapLikesToDto(likesByLogId.GetValueOrDefault(userLog.Id), likersById);

                if (userLog.IsCommentHidden && !canViewHiddenComments)
                {
                    userLog.Comment = string.Empty;
                }
            }

            var culture = await GetUserCultureAsync(userId);

            if (culture != null)
            {
                foreach (var userLog in userLogs)
                {
                    if (IsTranslatableKudosType(userLog.Type.Type))
                    {
                        userLog.Type.Name = TranslateKudos($"KudosType{userLog.Type.Name}", culture);
                    }
                }
            }

            return new KudosLogsEntriesDto<KudosUserLogDto>
            {
                KudosLogs = userLogs,
                TotalKudosCount = logCount
            };
        }

        public async Task<IEnumerable<WallKudosLogDto>> GetLastKudosLogsForWallAsync(
            UserAndOrganizationDto userAndOrg,
            int take = BusinessLayerConstants.WallKudosLogCount,
            int? beforeId = null,
            CancellationToken cancellationToken = default)
        {
            var logs = _kudosLogsDbSet
                .AsNoTracking()
                .Where(log =>
                    log.Status == KudosStatus.Approved &&
                    log.KudosSystemType != KudosTypeEnum.Minus &&
                    log.KudosSystemType != KudosTypeEnum.Refund &&
                    log.OrganizationId == userAndOrg.OrganizationId);

            if (beforeId.HasValue)
            {
                var cursorId = beforeId.Value;
                var cursor = await logs
                    .Where(log => log.Id == cursorId)
                    .Select(log => new { log.Created })
                    .FirstOrDefaultAsync(cancellationToken);

                if (cursor == null)
                {
                    logs = logs.Where(log => log.Id < cursorId);
                }
                else
                {
                    var cursorCreated = cursor.Created;
                    logs = logs.Where(log => log.Created <= cursorCreated && (log.Created < cursorCreated || log.Id < cursorId));
                }
            }

            var approvedKudos = await logs
                .Join(_usersDbSet, l => l.CreatedBy, s => s.Id, (log, sender) => new
                {
                    log.Id,
                    log.Comments,
                    log.Points,
                    log.Created,
                    log.PictureId,
                    log.KudosSystemType,
                    log.CreatedBy,
                    log.Likes,
                    SenderFirstName = sender.FirstName,
                    SenderLastName = sender.LastName,
                    SenderPictureId = sender.PictureId,
                    ReceiverId = log.Employee != null ? log.Employee.Id : null,
                    ReceiverFirstName = log.Employee != null ? log.Employee.FirstName : null,
                    ReceiverLastName = log.Employee != null ? log.Employee.LastName : null,
                    ReceiverPictureId = log.Employee != null ? log.Employee.PictureId : null
                })
                .OrderByDescending(x => x.Created)
                .ThenByDescending(x => x.Id)
                .Take(take)
                .ToListAsync(cancellationToken);

            var likersById = await GetLikersByIdAsync(approvedKudos.Select(x => x.Likes), cancellationToken);

            return approvedKudos
                .Select(x => new WallKudosLogDto
                {
                    Id = x.Id,
                    Comment = x.Comments,
                    Points = x.Points,
                    Created = x.Created,
                    PictureId = x.PictureId,
                    Receiver = new KudosLogUserDto
                    {
                        FullName = x.ReceiverId != null ? x.ReceiverFirstName + " " + x.ReceiverLastName : null,
                        Id = x.ReceiverId,
                        PictureId = x.ReceiverPictureId
                    },
                    Sender = new KudosLogUserDto
                    {
                        FullName = x.SenderFirstName + " " + x.SenderLastName,
                        Id = x.KudosSystemType == KudosTypeEnum.Send ? x.CreatedBy : null,
                        PictureId = x.KudosSystemType == KudosTypeEnum.Send ? x.SenderPictureId : null
                    },
                    Likes = MapLikesToDto(x.Likes, likersById)
                })
                .ToList();
        }

        public async Task ToggleLikeAsync(AddLikeDto addLikeDto, UserAndOrganizationDto userOrg)
        {
            await _kudosLogLikeLock.WaitAsync();

            try
            {
                var kudosLog = await _kudosLogsDbSet
                    .FirstOrDefaultAsync(log =>
                        log.Id == addLikeDto.Id &&
                        log.OrganizationId == userOrg.OrganizationId &&
                        log.Status == KudosStatus.Approved);

                if (kudosLog == null)
                {
                    throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Kudos log does not exist");
                }

                kudosLog.Likes ??= new LikesCollection();

                await _likeToggleService.ToggleAsync(kudosLog.Likes, addLikeDto, userOrg);

                await _uow.SaveChangesAsync(userOrg.UserId);
            }
            finally
            {
                _kudosLogLikeLock.Release();
            }
        }

        private async Task<Dictionary<string, ApplicationUser>> GetLikersByIdAsync(
            IEnumerable<LikesCollection> likesCollections,
            CancellationToken cancellationToken = default)
        {
            var likerIds = likesCollections
                .Where(likes => likes != null)
                .SelectMany(likes => likes.Select(like => like.UserId))
                .Distinct()
                .ToList();

            return likerIds.Count == 0
                ? new Dictionary<string, ApplicationUser>()
                : await _usersDbSet.Where(u => likerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, cancellationToken);
        }

        private static IEnumerable<LikeDto> MapLikesToDto(LikesCollection likes, IReadOnlyDictionary<string, ApplicationUser> usersById)
        {
            if (likes == null)
            {
                return new List<LikeDto>();
            }

            return likes
                .Select(like => new { User = usersById.GetValueOrDefault(like.UserId), Like = like })
                .Where(likeWithUserData => likeWithUserData.User != null)
                .Select(likeWithUserData => new LikeDto
                {
                    UserId = likeWithUserData.User.Id,
                    FullName = likeWithUserData.User.FullName,
                    PictureId = likeWithUserData.User.PictureId,
                    Type = likeWithUserData.Like.Type,
                    EmojiName = likeWithUserData.Like.EmojiName
                })
                .ToList();
        }

        public async Task<IEnumerable<KudosPieChartSliceDto>> GetKudosPieChartDataAsync(int organizationId, string userId)
        {
            await ValidateUserAsync(organizationId, userId);

            var user = await _usersDbSet
                .Where(u => u.Id == userId)
                .Select(u => new { u.EmploymentDate, u.Settings.CultureCode })
                .FirstOrDefaultAsync();
            var employmentDate = user?.EmploymentDate;

            var kudosLogs = await _kudosLogsDbSet
                .Where(kudos =>
                    kudos.EmployeeId == userId &&
                    kudos.Status == KudosStatus.Approved &&
                    (employmentDate == null || kudos.Created >= employmentDate) &&
                    kudos.KudosSystemType != KudosTypeEnum.Minus &&
                    kudos.KudosSystemType != KudosTypeEnum.Refund &&
                    kudos.KudosBasketId == null &&
                    kudos.OrganizationId == organizationId)
                .ToListAsync();

            var culture = user == null ? null : ToCulture(user.CultureCode);

            var pieChart = kudosLogs
                .GroupBy(log => log.KudosTypeName)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new KudosPieChartSliceDto
                {
                    TypeName = group.Key,
                    Name = culture != null && group.Any(log => IsTranslatableKudosType(log.KudosSystemType))
                        ? TranslateKudos($"KudosType{group.Key}", culture)
                        : group.Key,
                    Value = group.Sum(log => log.Points)
                })
                .ToList();

            return pieChart;
        }

        public async Task<IEnumerable<KudosTypeDto>> GetKudosTypesAsync(UserAndOrganizationDto userAndOrg)
        {
            var kudosTypes = (await _kudosTypesDbSet.ToListAsync()).Select(MapKudosTypesToDto).ToList();

            var culture = await GetUserCultureAsync(userAndOrg.UserId);

            if (culture == null)
            {
                return kudosTypes;
            }

            foreach (var kudosType in kudosTypes)
            {
                if (!IsTranslatableKudosType(kudosType.Type))
                {
                    continue;
                }

                kudosType.Name = TranslateKudos($"KudosType{kudosType.Name}", culture);
                kudosType.Description = TranslateKudos($"KudosType{kudosType.Name}Description", culture);
            }

            return kudosTypes;
        }

        // Null when the user does not exist, so callers leave names untranslated.
        private async Task<CultureInfo> GetUserCultureAsync(string userId)
        {
            var user = await _usersDbSet
                .Where(u => u.Id == userId)
                .Select(u => new { u.Settings.CultureCode })
                .FirstOrDefaultAsync();

            return user == null ? null : ToCulture(user.CultureCode);
        }

        private static CultureInfo ToCulture(string cultureCode) => CultureInfo.GetCultureInfo(cultureCode ?? BusinessLayerConstants.DefaultCulture);

        public async Task<int> GetKudosTypeIdAsync(string kudosTypeName)
        {
            var kudosTypeId = await _kudosTypesDbSet
                .Where(t => t.Name == kudosTypeName)
                .Select(t => t.Id)
                .FirstAsync();

            return kudosTypeId;
        }

        public async Task<int> GetKudosTypeIdAsync(KudosTypeEnum kudosType)
        {
            return await _kudosTypesDbSet
                .Where(t => t.Type == kudosType)
                .Select(t => t.Id)
                .FirstAsync();
        }

        public async Task<IEnumerable<UserKudosInformationDto>> GetApprovedKudosListAsync(string id, int organizationId, bool canViewHiddenComments)
        {
            await ValidateUserAsync(organizationId, id);

            var kudosLogs = await _kudosLogsDbSet
                .Where(log =>
                    log.EmployeeId == id &&
                    log.Status == KudosStatus.Approved &&
                    log.OrganizationId == organizationId)
                .Select(MapKudosLogsToKudosInformationDto())
                .ToListAsync();

            if (!canViewHiddenComments)
            {
                foreach (var kudosLog in kudosLogs.Where(log => log.IsCommentHidden))
                {
                    kudosLog.Comments = string.Empty;
                }
            }

            return kudosLogs;
        }

        public async Task ApproveKudosAsync(int kudosLogId, UserAndOrganizationDto userOrg)
        {
            var kudosLog = await _kudosLogsDbSet
                .Include(x => x.Employee)
                .FirstAsync(x => x.Id == kudosLogId && x.OrganizationId == userOrg.OrganizationId);

            kudosLog.Approve(userOrg.UserId);

            if (!kudosLog.IsRecipientDeleted())
            {
                if (kudosLog.IsMinus())
                {
                    _asyncRunner.Run<IKudosNotificationService>(async notifier => await notifier.NotifyApprovedKudosDecreaseRecipientAsync(kudosLog), _uow.ConnectionName);
                }
                else
                {
                    _asyncRunner.Run<IKudosNotificationService>(async notifier => await notifier.NotifyApprovedKudosRecipientAsync(kudosLog), _uow.ConnectionName);
                }
            }

            await _uow.SaveChangesAsync(false);

            await UpdateProfileKudosAsync(kudosLog.Employee, userOrg);
        }

        public async Task RejectKudosAsync(KudosRejectDto kudosRejectDto)
        {
            var kudosLog = await _kudosLogsDbSet
                .Include(x => x.Employee)
                .FirstAsync(x => x.Id == kudosRejectDto.Id && x.OrganizationId == kudosRejectDto.OrganizationId);

            kudosLog.Reject(kudosRejectDto.UserId, kudosRejectDto.KudosRejectionMessage);

            if (!kudosLog.IsRecipientDeleted())
            {
                _asyncRunner.Run<IKudosNotificationService>(async notifier => await notifier.NotifyRejectedKudosLogSenderAsync(kudosLog), _uow.ConnectionName);
            }

            await _uow.SaveChangesAsync(false);
        }

        public async Task<UserKudosDto> GetUserKudosInformationByIdAsync(string id, int organizationId)
        {
            var user = await _usersDbSet
                .Where(x => x.Id == id && x.OrganizationId == organizationId)
                .Select(MapUserToKudosDto())
                .FirstAsync();

            return user;
        }

        public async Task<decimal[]> GetMonthlyKudosStatisticsAsync(string id)
        {
            if (id == null)
            {
                return null;
            }

            var now = DateTime.UtcNow;
            var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var nextMonthStart = monthStart.AddMonths(1);

            // A range on Created keeps the predicate sargable, so it seeks the Created index
            // instead of scanning every log to compute Month and Year per row.
            var sentThisMonth = await _kudosLogRepository
                .Get(l => l.CreatedBy == id &&
                          l.Created >= monthStart &&
                          l.Created < nextMonthStart &&
                          l.KudosSystemType == KudosTypeEnum.Send)
                .SumAsync(l => (decimal?)l.Points) ?? 0m;

            var remaining = (await _applicationUserRepository.GetByIdAsync(id)).RemainingKudos;
            var maxAvailableToSend = _settings.KudosAvailableToSendPerMonth ?? BusinessLayerConstants.DefaultKudosAvailableToSendPerMonth;

            var availableToSendThisMonth = Math.Max(0, Math.Min(remaining, maxAvailableToSend - sentThisMonth));

            return new[] { sentThisMonth, availableToSendThisMonth };
        }

        public async Task AddKudosLogAsync(AddKudosLogDto kudosDto, decimal? points = null)
        {
            var kudosType = await GetKudosTypeUntrackedAsync(kudosDto.PointsTypeId);

            if (!await UserHasPermissionAsync(kudosDto, kudosType))
            {
                throw new ValidationException(ErrorCodes.KudosTypeNotFound);
            }

            await AddKudosRequestAsync(kudosDto, kudosType, points);
        }

        private async Task<bool> UserHasPermissionAsync(AddKudosLogDto kudosDto, KudosType kudosType)
        {
            if (kudosType is null)
            {
                return false;
            }

            if (kudosType.IsActive || kudosType.Type == KudosTypeEnum.Send)
            {
                return true;
            }

            return await HasKudosAdministratorPermissionAsync(kudosDto);
        }

        public async Task AddRefundKudosLogsAsync(IEnumerable<AddKudosLogDto> kudosLogs)
        {
            var logs = kudosLogs.ToList();
            var typeIds = logs.Select(log => log.PointsTypeId).Distinct().ToList();
            var typesById = await _kudosTypesDbSet
                .AsNoTracking()
                .Where(type => typeIds.Contains(type.Id))
                .ToDictionaryAsync(type => type.Id);
            var usersById = await GetUsersByIdAsync(logs.SelectMany(log => new[] { log.UserId, log.ReceivingUserIds.First() }));

            foreach (var log in logs)
            {
                var kudosDto = CreateKudosDto(log, usersById.GetValueOrDefault(log.UserId), typesById.GetValueOrDefault(log.PointsTypeId));

                kudosDto.ReceivingUser = _mapper.Map<ApplicationUserDto>(usersById[log.ReceivingUserIds.First()]);

                InsertKudosLog(kudosDto, KudosStatus.Approved);
            }
        }

        private async Task AddKudosRequestAsync(AddKudosLogDto kudosLog, KudosType kudosType, decimal? points)
        {
            var sendingUser = await _usersDbSet.FindAsync(kudosLog.UserId);
            var kudosDto = CreateKudosDto(kudosLog, sendingUser, kudosType, points);

            var receivingUsers = await _usersDbSet
                .Where(x => kudosLog.ReceivingUserIds.Contains(x.Id) && x.OrganizationId == kudosLog.OrganizationId)
                .ToListAsync();

            _kudosServiceValidator.CheckForEmptyUserList(receivingUsers);

            var isSend = kudosType.Type == KudosTypeEnum.Send;
            var minusKudosType = isSend ? await _kudosTypesDbSet.AsNoTracking().FirstAsync(n => n.Type == KudosTypeEnum.Minus) : null;
            var sentThisMonth = isSend ? await GetPointsSentThisMonthAsync(kudosLog) : 0m;

            foreach (var receivingUser in receivingUsers)
            {
                _kudosServiceValidator.ValidateUser(receivingUser);
                kudosDto.ReceivingUser = _mapper.Map<ApplicationUserDto>(receivingUser);
                kudosDto.IsCommentHidden = await IsMinusCommentHiddenAsync(kudosLog, kudosDto.KudosType.Type, receivingUser.Id);

                switch (kudosDto.KudosType.Type)
                {
                    case KudosTypeEnum.Minus:
                        await MinusKudosAsync(kudosDto);
                        break;

                    case KudosTypeEnum.Send:
                        SendKudos(kudosDto, minusKudosType, sentThisMonth);
                        break;

                    default:
                        AddNewKudos(kudosDto);
                        break;
                }
            }

            await _uow.SaveChangesAsync(false);

            if (!isSend)
            {
                return;
            }

            var notification = new KudosSentNotificationDto
            {
                OrganizationId = kudosLog.OrganizationId,
                SenderFullName = kudosDto.SendingUser.FullName,
                ReceiverIds = receivingUsers.Select(user => user.Id).ToList(),
                PointsPerReceiver = kudosDto.TotalKudosPointsInLog,
                Comment = kudosLog.Comment
            };

            _asyncRunner.Run<IKudosNotificationService>(async notifier => await notifier.NotifyAboutKudosSentAsync(notification), _uow.ConnectionName);

            // A second save on purpose: the sums are read after the new logs are stored, so they also
            // include logs that other requests stored in the meantime.
            await SetKudosToUserProfilesAsync(receivingUsers.Append(sendingUser), kudosLog);
            await _uow.SaveChangesAsync(kudosLog.UserId);
        }

        public async Task<IEnumerable<KudosBasicDataDto>> GetKudosStatsAsync(int months, int amount, int organizationId)
        {
            var rows = await BuildKudosStatsQuery(TabOne, months, amount, organizationId).ToListAsync();
            var employees = await GetEmployeesAsync(rows);

            return SelectTab(rows, employees, TabOne);
        }

        public async Task<KudosWidgetStatsDto> GetKudosWidgetStatsAsync(int tabOneMonths, int tabOneAmount, int tabTwoMonths, int tabTwoAmount, int organizationId)
        {
            // Both tabs differ only by their month window and row count, so their aggregates go out
            // as one UNION ALL round trip instead of two, and the two employee lookups they used to do
            // separately collapse into the single one below.
            var rows = await BuildKudosStatsQuery(TabOne, tabOneMonths, tabOneAmount, organizationId)
                .Concat(BuildKudosStatsQuery(TabTwo, tabTwoMonths, tabTwoAmount, organizationId))
                .ToListAsync();

            var employees = await GetEmployeesAsync(rows);

            return new KudosWidgetStatsDto
            {
                TabOne = SelectTab(rows, employees, TabOne),
                TabTwo = SelectTab(rows, employees, TabTwo)
            };
        }

        // Aggregates off IX_KudosLogs_OrganizationId_Status_Created and stops at the top `amount`
        // rows. Employees are resolved separately rather than joined here: joining inside the
        // aggregate leaves the optimizer no useful row estimate and it scans AspNetUsers instead
        // of seeking the handful of ids this returns.
        private IQueryable<KudosTabStatRow> BuildKudosStatsQuery(int tab, int months, int amount, int organizationId)
        {
            var date = DateTime.UtcNow.AddMonths(-months);

            return _kudosLogsDbSet
                .Where(log => log.OrganizationId == organizationId
                              && log.KudosBasketId == null
                              && log.Status == KudosStatus.Approved
                              && log.KudosSystemType != KudosTypeEnum.Minus
                              && log.Created >= date
                              && _usersDbSet.Any(user => user.Id == log.EmployeeId))
                .GroupBy(log => log.EmployeeId)
                .Select(group => new KudosTabStatRow
                {
                    Tab = tab,
                    EmployeeId = group.Key,
                    KudosAmount = group.Sum(log => log.Points)
                })
                .OrderByDescending(row => row.KudosAmount)
                .Take(amount);
        }

        // One seek-friendly lookup covering every id both tabs need.
        private async Task<Dictionary<string, StatEmployee>> GetEmployeesAsync(IEnumerable<KudosTabStatRow> rows)
        {
            var employeeIds = rows
                .Select(row => row.EmployeeId)
                .Where(id => id != null)
                .Distinct()
                .ToArray();

            if (employeeIds.Length == 0)
            {
                return new Dictionary<string, StatEmployee>();
            }

            return await _usersDbSet
                .Where(user => employeeIds.Contains(user.Id))
                .Select(user => new { user.Id, user.FirstName, user.LastName, user.PictureId })
                .ToDictionaryAsync(user => user.Id, user => new StatEmployee(user.FirstName + " " + user.LastName, user.PictureId));
        }

        // Employees missing from the lookup are dropped rather than throwing, which is what
        // the previous users.Single(...) call did when a log referenced a since-deleted user.
        private static List<KudosBasicDataDto> SelectTab(IEnumerable<KudosTabStatRow> rows, IReadOnlyDictionary<string, StatEmployee> employees, int tab)
        {
            return rows
                .Where(row => row.Tab == tab && row.EmployeeId != null && employees.ContainsKey(row.EmployeeId))
                .OrderByDescending(row => row.KudosAmount)
                .Select(row => new KudosBasicDataDto
                {
                    Id = row.EmployeeId,
                    Name = employees[row.EmployeeId].Name,
                    PictureId = employees[row.EmployeeId].PictureId,
                    KudosAmount = row.KudosAmount
                })
                .ToList();
        }

        public async Task UpdateProfileKudosAsync(ApplicationUser user, UserAndOrganizationDto userOrg)
        {
            await SetKudosToUserProfilesAsync(new[] { user }, userOrg);
            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task UpdateProfilesFromUserIdsAsync(IEnumerable<string> usersId, UserAndOrganizationDto userOrg)
        {
            var ids = usersId.ToList();
            var usersById = await GetUsersByIdAsync(ids);

            // The indexer throws for a user that no longer exists, so a lottery refund is flagged as
            // failed instead of being marked as refunded with someone left out.
            await SetKudosToUserProfilesAsync(ids.Select(id => usersById[id]).Distinct(), userOrg);
        }

        // One UNION ALL branch per user, so SQL Server seeks each user's logs. A single GROUP BY over
        // all the users reads fewer pages for a large group, but it scans the whole organization's
        // logs, which made the usual send to one or two people slower than a query per user.
        private async Task SetKudosToUserProfilesAsync(IEnumerable<ApplicationUser> users, UserAndOrganizationDto userOrg)
        {
            foreach (var batch in users.Chunk(ProfilesPerQuery))
            {
                var sumsByUserId = await batch
                    .Select(user => SumProfileKudos(user, userOrg.OrganizationId))
                    .Aggregate((all, next) => all.Concat(next))
                    .ToDictionaryAsync(sums => sums.EmployeeId, StringComparer.OrdinalIgnoreCase);

                foreach (var user in batch)
                {
                    SetKudosToUserProfile(user, sumsByUserId.GetValueOrDefault(user.Id));
                }
            }
        }

        private IQueryable<ProfileKudosSums> SumProfileKudos(ApplicationUser user, int organizationId)
        {
            var userId = user.Id;
            var employmentDate = user.EmploymentDate;

            return _kudosLogsDbSet
                .Where(log =>
                    log.EmployeeId == userId &&
                    log.Status == KudosStatus.Approved &&
                    log.Created >= employmentDate &&
                    log.OrganizationId == organizationId)
                .GroupBy(log => log.EmployeeId)
                .Select(group => new ProfileKudosSums
                {
                    EmployeeId = group.Key,
                    Received = group.Sum(log =>
                        log.KudosBasketId == null && log.KudosSystemType != KudosTypeEnum.Minus && log.KudosSystemType != KudosTypeEnum.Refund
                            ? log.Points
                            : 0m),
                    Spent = group.Sum(log => log.KudosBasketId != null || log.KudosSystemType == KudosTypeEnum.Minus ? log.Points : 0m),
                    Refunded = group.Sum(log => log.KudosBasketId == null && log.KudosSystemType == KudosTypeEnum.Refund ? log.Points : 0m)
                });
        }

        // No sums means the user has no logs to count.
        private static void SetKudosToUserProfile(ApplicationUser user, ProfileKudosSums sums)
        {
            user.TotalKudos = Math.Round(sums?.Received ?? 0, MidpointRounding.AwayFromZero);
            user.SpentKudos = Math.Round((sums?.Spent ?? 0) - (sums?.Refunded ?? 0), MidpointRounding.AwayFromZero);
            user.RemainingKudos = user.TotalKudos - user.SpentKudos;
        }

        private async Task<Dictionary<string, ApplicationUser>> GetUsersByIdAsync(IEnumerable<string> userIds)
        {
            var ids = userIds.Distinct().ToList();

            return await _usersDbSet
                .Where(user => ids.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, StringComparer.OrdinalIgnoreCase);
        }

        public async Task<bool> HasPendingKudosAsync(string employeeId)
        {
            IList<KudosLog> kudosLogs = await _kudosLogsDbSet.Where(e => e.EmployeeId == employeeId && e.Status == KudosStatus.Pending).ToListAsync();

            return kudosLogs.Any();
        }

        private static Expression<Func<ApplicationUser, UserKudosDto>> MapUserToKudosDto()
        {
            return x => new UserKudosDto
            {
                FirstName = x.FirstName,
                LastName = x.LastName,
                PictureId = x.PictureId,
                RemainingKudos = x.RemainingKudos,
                SpentKudos = x.SpentKudos,
                TotalKudos = x.TotalKudos
            };
        }

        private async Task ValidateUserAsync(int organizationId, string userId)
        {
            var userExists = await _usersDbSet.AnyAsync(x => x.Id == userId && x.OrganizationId == organizationId);

            _kudosServiceValidator.CheckIfUserExists(userExists);
        }

        private Expression<Func<KudosLog, UserKudosInformationDto>> MapKudosLogsToKudosInformationDto()
        {
            return x => new UserKudosInformationDto
            {
                Comments = x.Comments,
                IsCommentHidden = x.IsCommentHidden,
                Created = x.Created,
                MultiplyBy = x.MultiplyBy,
                Points = x.Points,
                Type = new KudosTypeDto
                {
                    Name = x.KudosTypeName,
                    Value = x.KudosTypeValue
                },
                Sender = _mapper.Map<ApplicationUserDto>(_usersDbSet.FirstOrDefault(u => u.Id == x.CreatedBy))
            };
        }

        private static int EntriesCountToSkip(int pageRequested)
        {
            return (pageRequested - LastPage) * BusinessLayerConstants.MaxKudosLogsPerPage;
        }

        private async Task ValidateKudosTypeNameIsUniqueAsync(string name, int? excludedTypeId = null)
        {
            var lowerCaseName = name?.ToLower();

            var typesWithSameName = _kudosTypesDbSet.Where(type => type.Name.ToLower() == lowerCaseName);

            if (excludedTypeId.HasValue)
            {
                typesWithSameName = typesWithSameName.Where(type => type.Id != excludedTypeId.Value);
            }

            if (await typesWithSameName.AnyAsync())
            {
                throw new ValidationException(ErrorCodes.KudosTypeNameAlreadyExists, "Kudos type name should be unique");
            }
        }

        private static KudosTypeDto MapKudosTypesToDto(KudosType kudosType)
        {
            return new KudosTypeDto
            {
                Id = kudosType.Id,
                Name = kudosType.Name,
                Value = kudosType.Value,
                Type = kudosType.Type,
                Description = kudosType.Description,
                IsNecessary = kudosType.Type == KudosTypeEnum.Send ||
                              kudosType.Type == KudosTypeEnum.Minus ||
                              kudosType.Type == KudosTypeEnum.Other,
                IsActive = kudosType.IsActive
            };
        }

        private Task<KudosType> GetKudosTypeUntrackedAsync(int id) =>
            _kudosTypesDbSet.AsNoTracking().FirstOrDefaultAsync(type => type.Id == id);

        private AddKudosDto CreateKudosDto(AddKudosLogDto kudosLog, ApplicationUser sendingUser, KudosType kudosType, decimal? overridenPoints = null)
        {
            _kudosServiceValidator.ValidateUser(sendingUser);
            _kudosServiceValidator.ValidateKudosType(kudosType);

            return new AddKudosDto
            {
                KudosLog = kudosLog,
                KudosType = MapKudosTypesToDto(kudosType),
                SendingUser = _mapper.Map<ApplicationUserDto>(sendingUser),
                TotalKudosPointsInLog = overridenPoints ?? kudosLog.MultiplyBy * kudosType?.Value ?? 0,
                PictureId = kudosLog.PictureId
            };
        }

        public async Task AddLotteryKudosLogAsync(AddKudosLogDto kudosLogDto, UserAndOrganizationDto userOrg)
        {
            var sendingUser = await _usersDbSet.FindAsync(kudosLogDto.UserId);
            var kudosType = await GetKudosTypeUntrackedAsync(kudosLogDto.PointsTypeId);
            var kudosDto = CreateKudosDto(kudosLogDto, sendingUser, kudosType);

            var receivingUser = await _usersDbSet
                .FirstOrDefaultAsync(x => x.Id == kudosLogDto.UserId && x.OrganizationId == kudosLogDto.OrganizationId);

            if (receivingUser == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "User not found");
            }

            kudosDto.ReceivingUser = _mapper.Map<ApplicationUserDto>(receivingUser);

            InsertKudosLog(kudosDto, KudosStatus.Approved);

            await _uow.SaveChangesAsync(false);

            await UpdateProfileKudosAsync(_mapper.Map<ApplicationUser>(kudosDto.SendingUser), userOrg);
        }

        private async Task MinusKudosAsync(AddKudosDto kudos)
        {
            var hasKudosAdminPermission = await HasKudosAdministratorPermissionAsync(kudos.KudosLog);
            var hasKudosServiceRequestCategoryPermission = await HasKudosServiceRequestCategoryPermissionsAsync();
            _kudosServiceValidator.ValidateKudosMinusPermission(hasKudosAdminPermission || hasKudosServiceRequestCategoryPermission);

            InsertKudosLog(kudos, KudosStatus.Pending);
        }

        private void SendKudos(AddKudosDto kudos, KudosType minusKudosType, decimal sentThisMonth)
        {
            ValidateSendKudos(kudos, sentThisMonth);

            InsertKudosLog(kudos, KudosStatus.Approved);
            InsertKudosLog(GenerateLogForKudosMinusOperation(kudos, minusKudosType), KudosStatus.Approved);

            kudos.TotalPointsSent += kudos.TotalKudosPointsInLog;
        }

        private void ValidateSendKudos(AddKudosDto kudos, decimal sentThisMonth)
        {
            _kudosServiceValidator.ValidateSendingToSameUserAsReceiving(kudos.SendingUser.Id, kudos.ReceivingUser.Id);

            _kudosServiceValidator.ValidateUserAvailableKudos(kudos.SendingUser.RemainingKudos, kudos.TotalKudosPointsInLog * kudos.KudosLog.ReceivingUserIds.Count());

            var availableToSendPerMonth = _settings.KudosAvailableToSendPerMonth ?? BusinessLayerConstants.DefaultKudosAvailableToSendPerMonth;
            _kudosServiceValidator.ValidateUserAvailableKudosToSendPerMonth(
                kudos.TotalKudosPointsInLog,
                availableToSendPerMonth - sentThisMonth - kudos.TotalPointsSent);
        }

        private static AddKudosDto GenerateLogForKudosMinusOperation(AddKudosDto kudos, KudosType minusKudosType)
        {
            var kudosLogForMinusKudos = new AddKudosLogDto
            {
                PointsTypeId = minusKudosType.Id,
                Comment = kudos.KudosLog.Comment,
                MultiplyBy = kudos.KudosLog.MultiplyBy,
                OrganizationId = kudos.KudosLog.OrganizationId,
                UserId = kudos.KudosLog.UserId
            };

            var minusKudos = new AddKudosDto
            {
                KudosLog = kudosLogForMinusKudos,
                ReceivingUser = kudos.SendingUser,
                SendingUser = kudos.ReceivingUser,
                TotalKudosPointsInLog = kudos.TotalKudosPointsInLog,
                KudosType = MapKudosTypesToDto(minusKudosType),
                PictureId = kudos.PictureId,
                SentToId = kudos.ReceivingUser.Id
            };

            return minusKudos;
        }

        private void AddNewKudos(AddKudosDto kudos)
        {
            InsertKudosLog(kudos, KudosStatus.Pending);
        }

        private async Task<decimal> GetPointsSentThisMonthAsync(UserAndOrganizationDto userOrg)
        {
            var timestamp = DateTime.UtcNow;
            var monthStart = new DateTime(timestamp.Year, timestamp.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var nextMonthStart = monthStart.AddMonths(1);

            // Range form for the same reason as GetMonthlyKudosStatisticsAsync.
            return await _kudosLogsDbSet
                .Where(l => l.CreatedBy == userOrg.UserId &&
                            l.Created >= monthStart &&
                            l.Created < nextMonthStart &&
                            l.KudosSystemType == KudosTypeEnum.Send &&
                            l.OrganizationId == userOrg.OrganizationId)
                .SumAsync(p => (decimal?)p.Points) ?? 0m;
        }

        // The flag is read from the service request, never from the caller, so a log can only
        // be hidden by the request's own privacy choice and only when it deducts for its author.
        private async Task<bool> IsMinusCommentHiddenAsync(AddKudosLogDto kudosLog, KudosTypeEnum kudosType, string receivingUserId)
        {
            if (kudosType != KudosTypeEnum.Minus || !kudosLog.ServiceRequestId.HasValue)
            {
                return false;
            }

            return await _serviceRequestsDbSet
                .AsNoTracking()
                .AnyAsync(request =>
                    request.Id == kudosLog.ServiceRequestId.Value &&
                    request.OrganizationId == kudosLog.OrganizationId &&
                    request.EmployeeId == receivingUserId &&
                    request.IsKudosCommentHidden);
        }

        private void InsertKudosLog(AddKudosDto kudos, KudosStatus status)
        {
            var log = new KudosLog
            {
                CreatedBy = kudos.KudosLog.UserId,
                EmployeeId = kudos.ReceivingUser.Id,
                ModifiedBy = kudos.KudosLog.UserId,
                MultiplyBy = kudos.KudosLog.MultiplyBy,
                KudosTypeName = kudos.KudosType.Name,
                KudosTypeValue = kudos.KudosType.Value,
                KudosSystemType = kudos.KudosType.Type,
                Status = status,
                Comments = kudos.KudosLog.Comment,
                Created = DateTime.UtcNow,
                Modified = DateTime.UtcNow,
                OrganizationId = kudos.KudosLog.OrganizationId,
                Points = kudos.TotalKudosPointsInLog,
                PictureId = kudos.PictureId,
                SentToId = kudos.SentToId,
                IsCommentHidden = kudos.IsCommentHidden
            };

            _kudosLogsDbSet.Add(log);
        }

        private async Task<bool> HasKudosAdministratorPermissionAsync(UserAndOrganizationDto userAndOrg)
        {
            return await _permissionService.UserHasPermissionAsync(userAndOrg, AdministrationPermissions.Kudos);
        }

        private async Task<bool> HasKudosServiceRequestCategoryPermissionsAsync()
        {
            ApplicationUser kudosServiceRequestCategory;

            try
            {
                kudosServiceRequestCategory = await _usersDbSet
                    .Include(x => x.ServiceRequestCategoriesAssigned)
                    .FirstOrDefaultAsync(x => x.ServiceRequestCategoriesAssigned.Any(y => y.Name == "Kudos"));
            }
            catch (ArgumentNullException)
            {
                return false;
            }

            if (kudosServiceRequestCategory == null)
            {
                return false;
            }

            return true;
        }

        public async Task<WelcomeKudosDto> GetWelcomeKudosAsync()
        {
            var welcomeKudos = await _kudosTypesDbSet
                .Where(kudosType => kudosType.Type == KudosTypeEnum.Welcome)
                .Select(kudosType => new WelcomeKudosDto
                {
                    WelcomeKudosAmount = kudosType.Value,
                    WelcomeKudosComment = kudosType.Description,
                    WelcomeKudosIsActive = kudosType.IsActive
                })
                .FirstOrDefaultAsync();

            if (welcomeKudos == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Welcome kudos not found");
            }

            return welcomeKudos;
        }

        public async Task RemoveWelcomeKudosWithoutPermissionAsync(IReadOnlyCollection<string> userIds, int organizationId)
        {
            if (userIds.Count == 0)
            {
                return;
            }

            var withKudos = _usersDbSet
                .Where(_permissionService.OnlyUsersWithPermission(BasicPermissions.Kudos))
                .Select(user => user.Id);
            var withoutKudos = _usersDbSet
                .Where(user => user.OrganizationId == organizationId && userIds.Contains(user.Id) && !withKudos.Contains(user.Id))
                .Select(user => user.Id);

            var welcomeKudos = await _kudosLogsDbSet
                .Where(log => log.OrganizationId == organizationId
                              && log.KudosSystemType == KudosTypeEnum.Welcome
                              && log.Status == KudosStatus.Pending
                              && withoutKudos.Contains(log.EmployeeId))
                .ToListAsync();

            if (welcomeKudos.Count == 0)
            {
                return;
            }

            _kudosLogsDbSet.RemoveRange(welcomeKudos);
            await _uow.SaveChangesAsync(false);
        }

        private string TranslateKudos(string textToTranslate, CultureInfo culture)
        {
            return ResourceUtilities.GetResourceValue(_resourceManager, textToTranslate, culture);
        }

        private static bool IsTranslatableKudosType(KudosTypeEnum type)
        {
            return type == KudosTypeEnum.Send ||
                   type == KudosTypeEnum.Minus ||
                   type == KudosTypeEnum.Other;
        }

        // Carries which leaderboard a row belongs to through the UNION ALL in
        // GetKudosWidgetStatsAsync. Needs settable properties and a parameterless constructor so
        // EF Core can project both halves of the set operation into the same type.
        private sealed class KudosTabStatRow
        {
            public int Tab { get; set; }

            public string EmployeeId { get; set; }

            public decimal KudosAmount { get; set; }
        }

        private sealed record StatEmployee(string Name, string PictureId);

        private sealed class ProfileKudosSums
        {
            public string EmployeeId { get; set; }

            public decimal Received { get; set; }

            public decimal Spent { get; set; }

            public decimal Refunded { get; set; }
        }
    }
}
