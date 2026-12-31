using Microsoft.EntityFrameworkCore;
﻿using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Posts;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.Domain.Services.Organizations;
using Shrooms.Domain.Services.UserService;
using Shrooms.Domain.Services.Wall.Posts;
using Shrooms.Resources.Emails;
using Shrooms.Resources.Models.Walls.Posts;
using MultiwallPost = Shrooms.DataLayer.EntityModels.Models.Multiwall.Post;
using MultiwallWall = Shrooms.DataLayer.EntityModels.Models.Multiwall.Wall;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Wall;

namespace Shrooms.Domain.Services.Email.Posting
{
    public class PostNotificationService : NotificationServiceBase, IPostNotificationService
    {
        private readonly IUserService _userService;
        private readonly IPostService _postService;
        private readonly IApplicationSettings _appSettings;
        private readonly IOrganizationService _organizationService;
        private readonly IEmailMarkdownRenderer _emailMarkdownRenderer;
        private readonly IPermissionService _permissionService;

        private readonly DbSet<MultiwallWall> _wallsDbSet;
        private readonly DbSet<MultiwallPost> _postsDbSet;
        private readonly DbSet<Event> _eventsDbSet;
        private readonly DbSet<Project> _projectsDbSet;

        public PostNotificationService(
            IUnitOfWork2 uow,
            IUserService userService,
            IPostService postService,
            IMailTemplate mailTemplate,
            IMailingService mailingService,
            IApplicationSettings appSettings,
            IOrganizationService organizationService,
            IEmailMarkdownRenderer emailMarkdownRenderer,
            IPermissionService permissionService)
            :
            base(appSettings, mailTemplate, mailingService)
        {
            _appSettings = appSettings;
            _userService = userService;
            _postService = postService;
            _organizationService = organizationService;
            _emailMarkdownRenderer = emailMarkdownRenderer;
            _permissionService = permissionService;

            _wallsDbSet = uow.GetDbSet<MultiwallWall>();
            _postsDbSet = uow.GetDbSet<MultiwallPost>();
            _eventsDbSet = uow.GetDbSet<Event>();
            _projectsDbSet = uow.GetDbSet<Project>();
        }

        public async Task NotifyAboutNewPostAsync(NewlyCreatedPostDto post)
        {
            var postAuthor = await _userService.GetUserContactAsync(post.User.UserId);

            var organization = await _organizationService.GetOrganizationByIdAsync(postAuthor.OrganizationId);
            var wall = await _wallsDbSet.SingleAsync(w => w.Id == post.WallId);
            var readPermission = WallReadPermission.For(wall.Type);

            var mentionedUsers = await KeepUsersWithPermissionAsync(await _userService.GetUsersWithMentionNotificationsAsync(post.MentionedUsersIds.Distinct()), readPermission);

            var wallUsersEmails = await _permissionService.FilterEmailsByPermissionAsync(await _userService.GetWallUsersEmailsAsync(postAuthor.Email, wall), readPermission);

            var destinationEmails = wallUsersEmails.Except(mentionedUsers.Select(x => x.Email)).ToList();

            if (destinationEmails.Any())
            {
                await SendWallSubscriberEmailsAsync(post, destinationEmails, postAuthor, organization, wall);
            }

            if (mentionedUsers.Any())
            {
                await SendMentionerUserEmailsAsync(post.Id, postAuthor.FullName, mentionedUsers, organization);
            }
        }

        public async Task NotifyMentionedUsersAsync(EditPostDto editPostDto, IEnumerable<string> mentionedUserIds)
        {
            var ids = mentionedUserIds?.Distinct().ToList();

            if (ids == null || !ids.Any())
            {
                return;
            }

            var wallType = await _postsDbSet
                .Where(p => p.Id == editPostDto.Id)
                .Select(p => p.Wall.Type)
                .SingleAsync();

            var mentionedUsers = await KeepUsersWithPermissionAsync(await _userService.GetUsersWithMentionNotificationsAsync(ids), WallReadPermission.For(wallType));

            if (!mentionedUsers.Any())
            {
                return;
            }

            var organization = await _organizationService.GetOrganizationByIdAsync(editPostDto.OrganizationId);
            var postAuthor = await _postService.GetPostCreatorByIdAsync(editPostDto.Id);

            await SendMentionerUserEmailsAsync(editPostDto.Id, postAuthor.FullName, mentionedUsers, organization);
        }

        private async Task SendMentionerUserEmailsAsync(int postId, string postAuthorFullName, IEnumerable<UserContactDto> mentionedUsers, Organization organization)
        {
            var organizationShortName = organization.ShortName;
            var postBody = await _postService.GetPostBodyAsync(postId);
            var convertedPostBody = await _emailMarkdownRenderer.RenderAsync(postBody, organization.Id, organizationShortName);

            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organizationShortName);
            var postUrl = _appSettings.WallPostUrl(organizationShortName, postId);
            var subject = Posts.NewMentionEmailSubject;

            foreach (var mentionedUser in mentionedUsers)
            {
                var newMentionTemplateViewModel = new NewMentionTemplateViewModel(
                    subject,
                    mentionedUser.FullName,
                    postAuthorFullName,
                    postUrl,
                    userNotificationSettingsUrl,
                    convertedPostBody);

                await SendSingleEmailAsync(
                    mentionedUser.Email,
                    subject,
                    newMentionTemplateViewModel,
                    EmailTemplateCacheKeys.NewMention);
            }
        }

        private async Task SendWallSubscriberEmailsAsync(
            NewlyCreatedPostDto post,
            IEnumerable<string> destinationEmails,
            UserContactDto postCreator,
            Organization organization,
            MultiwallWall wall)
        {
            var postLink = await GetPostLinkAsync(post.WallType, post.WallId, organization.ShortName, post.Id);
            var authorPictureUrl = _appSettings.PictureUrl(organization.ShortName, postCreator.PictureId);
            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organization);
            var subject = CreateSubject(Templates.NewWallPostEmailSubject, wall.Name, postCreator.FullName);
            var body = await _emailMarkdownRenderer.RenderAsync(post.MessageBody, organization.Id, organization.ShortName);

            var emailTemplateViewModel = new NewWallPostEmailTemplateViewModel(WallEmailPresentation.GetPostTitle(wall),
                wall.Name,
                WallEmailPresentation.GetEyebrow(wall),
                authorPictureUrl,
                postCreator.FullName,
                postLink,
                body,
                userNotificationSettingsUrl,
                WallEmailPresentation.GetActionButtonTitle(wall));

            await SendMultipleEmailsAsync(
                destinationEmails,
                subject,
                emailTemplateViewModel,
                EmailTemplateCacheKeys.NewWallPost);
        }

        private async Task<List<UserContactDto>> KeepUsersWithPermissionAsync(IEnumerable<UserContactDto> users, string permissionName)
        {
            var userList = users.ToList();
            var permittedIds = (await _permissionService.FilterUserIdsByPermissionAsync(userList.Select(u => u.Id), permissionName)).ToHashSet();

            return userList.Where(u => permittedIds.Contains(u.Id)).ToList();
        }

        private async Task<string> GetPostLinkAsync(WallType wallType, int wallId, string orgName, int postId)
        {
            switch (wallType)
            {
                case WallType.Events:
                    var eventId = await _eventsDbSet
                        .Where(x => x.WallId == wallId)
                        .Select(x => x.Id)
                        .FirstAsync();
                    return _appSettings.EventUrl(orgName, eventId.ToString());

                case WallType.Project:
                    var projectId = await _projectsDbSet
                        .Where(x => x.WallId == wallId)
                        .Select(x => x.Id)
                        .FirstAsync();

                    return _appSettings.ProjectUrl(orgName, projectId.ToString());

                default:
                    return _appSettings.WallPostUrl(orgName, postId);
            }
        }
    }
}
