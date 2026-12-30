using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Presentation.Api.Controllers;
using Shrooms.Presentation.WebViewModels.Models.Certificate;
using Shrooms.Presentation.WebViewModels.Models.Exam;
using Shrooms.Tests.Extensions;
using Shrooms.Tests.ModelMappings;

namespace Shrooms.Tests.Controllers.WebApi
{
    /// <summary>
    /// Certificate/Put against an in-memory database: whose certificate a caller may change.
    /// </summary>
    [TestFixture]
    public class CertificateControllerTests
    {
        private const int OrganizationId = 1;

        // The user SetUpControllerForTesting signs in.
        private const string CallerId = "1";
        private const string ColleagueId = "colleague";

        private const int CallerCertificateId = 1;
        private const int ColleagueCertificateId = 2;

        private ShroomsDbContext _dbContext;
        private IPermissionService _permissionService;
        private CertificateController _certificateController;

        [SetUp]
        public async Task TestInitializer()
        {
            var options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            _dbContext = new ShroomsDbContext(options);

            var exams = new[] { 1, 2 }
                .Select(id => new Exam { Id = id, Title = $"Exam {id}", Number = $"{id}", OrganizationId = OrganizationId })
                .ToList();
            _dbContext.Set<Exam>().AddRange(exams);
            _dbContext.Certificates.AddRange(
                CompletedCertificate(CallerCertificateId, CallerId, exams),
                CompletedCertificate(ColleagueCertificateId, ColleagueId, exams));
            await _dbContext.SaveChangesAsync(false);
            _dbContext.ChangeTracker.Clear();

            var appSettings = Substitute.For<IApplicationSettings>();
            appSettings.DefaultOrganizationId.Returns(OrganizationId);
            _permissionService = Substitute.For<IPermissionService>();

            _certificateController = new CertificateController(ModelMapper.Create(), new EfUnitOfWork(_dbContext, appSettings), _permissionService);
            _certificateController.SetUpControllerForTesting();
        }

        [TearDown]
        public void TestCleanup()
        {
            _dbContext.Dispose();
        }

        [TestCase(CallerId)]
        [TestCase(ColleagueId)]
        public async Task Put_SomeoneElsesCertificate_IsRefusedWhicheverOwnerIsSent(string sentOwnerId)
        {
            var response = await _certificateController.Put(InProgressWithoutExams(ColleagueCertificateId, sentOwnerId));

            Assert.That(response.GetStatusCode(), Is.EqualTo(HttpStatusCode.BadRequest));
            var certificate = await GetCertificateAsync(ColleagueCertificateId);
            Assert.That(certificate.InProgress, Is.False);
            Assert.That(certificate.Exams.Select(exam => exam.Id), Is.EquivalentTo(new[] { 1, 2 }));
        }

        [Test]
        public async Task Put_OwnCertificate_ChangesIt()
        {
            var request = InProgressWithoutExams(CallerCertificateId, CallerId);
            request.Exams = new[] { new ExamPostViewModel { Id = 2 } };

            var response = await _certificateController.Put(request);

            Assert.That(response.GetStatusCode(), Is.EqualTo(HttpStatusCode.OK));
            var certificate = await GetCertificateAsync(CallerCertificateId);
            Assert.That(certificate.InProgress, Is.True);
            Assert.That(certificate.Exams.Select(exam => exam.Id), Is.EquivalentTo(new[] { 2 }));
        }

        [Test]
        public async Task Put_SomeoneElsesCertificateAsAdministrator_ChangesItAndKeepsTheOwner()
        {
            _permissionService
                .UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(user => user.UserId == CallerId), AdministrationPermissions.Certificate)
                .Returns(true);

            var response = await _certificateController.Put(InProgressWithoutExams(ColleagueCertificateId, CallerId));

            Assert.That(response.GetStatusCode(), Is.EqualTo(HttpStatusCode.OK));
            var certificate = await GetCertificateAsync(ColleagueCertificateId);
            Assert.That(certificate.InProgress, Is.True);
            Assert.That(certificate.Exams, Is.Empty);
            Assert.That(certificate.ApplicationUserId, Is.EqualTo(ColleagueId));
        }

        [Test]
        public async Task Put_UnknownCertificate_IsNotFound()
        {
            var response = await _certificateController.Put(InProgressWithoutExams(999, CallerId));

            Assert.That(response.GetStatusCode(), Is.EqualTo(HttpStatusCode.NotFound));
        }

        private static Certificate CompletedCertificate(int id, string ownerId, IEnumerable<Exam> exams)
        {
            return new Certificate
            {
                Id = id,
                Name = $"Certificate {id}",
                ApplicationUserId = ownerId,
                OrganizationId = OrganizationId,
                InProgress = false,
                Exams = exams.ToList()
            };
        }

        private static CertificatePostViewModel InProgressWithoutExams(int id, string ownerId)
        {
            return new CertificatePostViewModel
            {
                Id = id,
                Name = "x",
                ApplicationUserId = ownerId,
                InProgress = true,
                Exams = Array.Empty<ExamPostViewModel>()
            };
        }

        private async Task<Certificate> GetCertificateAsync(int id)
        {
            _dbContext.ChangeTracker.Clear();
            return await _dbContext.Certificates.Include(certificate => certificate.Exams).SingleAsync(certificate => certificate.Id == id);
        }
    }
}
