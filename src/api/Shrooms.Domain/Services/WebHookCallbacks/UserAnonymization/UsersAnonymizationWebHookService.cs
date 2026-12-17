using Microsoft.EntityFrameworkCore;
using System;
using Microsoft.Extensions.Configuration;
using System.Linq;
using System.Threading.Tasks;
using Shrooms.Contracts.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Picture;

namespace Shrooms.Domain.Services.WebHookCallbacks.UserAnonymization
{
    public class UsersAnonymizationWebHookService : IUsersAnonymizationWebHookService
    {
        private readonly int _anonymizeUsersAfterDays;
        private readonly int _anonymizeUsersPerRequest;

        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<Organization> _organizationsDbSet;

        private readonly IUnitOfWork2 _uow;
        private readonly IPictureService _pictureService;

        public UsersAnonymizationWebHookService(IUnitOfWork2 uow, IPictureService pictureService, IConfiguration configuration)
        {
            _anonymizeUsersAfterDays = int.TryParse(configuration["AnonymizeUsersAfterDays"], out var days) ? days : 14;
            _anonymizeUsersPerRequest = int.TryParse(configuration["AnonymizeUsersPerRequest"], out var perReq) ? perReq : 10;

            _usersDbSet = uow.GetDbSet<ApplicationUser>();
            _organizationsDbSet = uow.GetDbSet<Organization>();

            _pictureService = pictureService;
            _uow = uow;
        }

        public async Task AnonymizeUsersAsync(string organizationName)
        {
            var organization = await _organizationsDbSet.FirstAsync(org => org.ShortName == organizationName);

            var cutoffDate = DateTime.UtcNow.AddDays(-_anonymizeUsersAfterDays);
            var usersToAnonymize = await _usersDbSet
                .Include(u => u.Settings)
                .Where(u => u.IsDeleted &&
                            u.OrganizationId == organization.Id &&
                            !u.IsAnonymized &&
                            u.Modified <= cutoffDate)
                .Take(_anonymizeUsersPerRequest)
                .ToListAsync();

            foreach (var user in usersToAnonymize)
            {
                // The photo is the user's own data: delete even if referenced (PutPersonalInfo stops users adopting foreign keys).
                // Delete before the save so a storage failure leaves the user for the next run.
                if (!string.IsNullOrEmpty(user.PictureId))
                {
                    await _pictureService.RemoveImageIgnoringReferencesAsync(user.PictureId, organization.Id);
                }

                await AnonymizeAsync(user, organization.Id);

                await _uow.SaveChangesAsync();
            }
        }

        private async Task AnonymizeAsync(ApplicationUser user, int organizationId)
        {
            var randomString = Guid.NewGuid().ToString();

            user.Email = randomString;
            user.NormalizedEmail = randomString.ToUpperInvariant();
            user.FirstName = randomString;
            user.LastName = randomString;
            user.PhoneNumber = randomString;
            user.UserName = randomString;
            user.NormalizedUserName = randomString.ToUpperInvariant();
            user.FacebookEmail = randomString;
            user.GoogleEmail = randomString;
            user.MicrosoftEmail = randomString;
            user.Bio = string.Empty;
            user.PictureId = string.Empty;
            user.BirthDay = DateTime.UtcNow;
            user.IsAnonymized = true;

            // UI preferences can hold names (e.g. favourite walls); culture and time zone identify no one.
            if (user.Settings != null)
            {
                user.Settings.Preferences = null;
            }

            // The pre-migration copy in AspNetUsers holds the same document.
#pragma warning disable CS0618
            user.WallWidgetPreferences = null;
#pragma warning restore CS0618
        }
    }
}