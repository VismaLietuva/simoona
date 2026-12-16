using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Books;
using Shrooms.Domain.Services.Organizations;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.UserService;
using Shrooms.Premium.DataTransferObjects;
using Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Premium.DataTransferObjects.Models.Books;
using Shrooms.Premium.DataTransferObjects.Models.Books.BookDetails;
using Shrooms.Premium.DataTransferObjects.Models.Books.BooksByOffice;
using Shrooms.Premium.Domain.DomainExceptions.Book;
using Shrooms.Premium.Domain.DomainServiceValidators.Books;
using Shrooms.Premium.Domain.Services.Books;
using Shrooms.Premium.Infrastructure.GoogleBookApiService;
using Shrooms.Tests.Extensions;

namespace Shrooms.Premium.Tests.DomainService
{
    [TestFixture]
    public class BookServiceTests
    {
        private DbSet<Book> _booksDbSet;
        private DbSet<Office> _officesDbSet;
        private DbSet<ApplicationUser> _userDbSet;
        private DbSet<BookOffice> _bookOfficesDbSet;
        private DbSet<BookLog> _bookLogsDbSet;
        private IBookService _bookService;
        private IApplicationSettings _appSettings;
        private IRoleService _roleService;
        private IUserService _userService;
        private IMailingService _mailingService;
        private IMailTemplate _mailTemplate;
        private IOrganizationService _organizationService;
        private IBookInfoService _bookInfoService;
        private BookServiceValidator _bookServiceValidator;
        private IBookMobileServiceValidator _validationService;

        [SetUp]
        public void TestInitializer()
        {
            var uow = Substitute.For<IUnitOfWork2>();
            _bookOfficesDbSet = Substitute.For<DbSet<BookOffice>, IQueryable<BookOffice>, IAsyncEnumerable<BookOffice>>();
            uow.GetDbSet<BookOffice>().Returns(_bookOfficesDbSet);

            _bookLogsDbSet = Substitute.For<DbSet<BookLog>, IQueryable<BookLog>, IAsyncEnumerable<BookLog>>();
            uow.GetDbSet<BookLog>().Returns(_bookLogsDbSet);

            _booksDbSet = Substitute.For<DbSet<Book>, IQueryable<Book>, IAsyncEnumerable<Book>>();
            uow.GetDbSet<Book>().Returns(_booksDbSet);

            _officesDbSet = Substitute.For<DbSet<Office>, IQueryable<Office>, IAsyncEnumerable<Office>>();
            uow.GetDbSet<Office>().Returns(_officesDbSet);

            _userDbSet = Substitute.For<DbSet<ApplicationUser>, IQueryable<ApplicationUser>, IAsyncEnumerable<ApplicationUser>>();
            uow.GetDbSet<ApplicationUser>().Returns(_userDbSet);

            _appSettings = Substitute.For<IApplicationSettings>();
            _validationService = Substitute.For<IBookMobileServiceValidator>();
            _bookInfoService = Substitute.For<IBookInfoService>();
            _roleService = Substitute.For<IRoleService>();
            _userService = Substitute.For<IUserService>();
            _mailingService = Substitute.For<IMailingService>();
            _mailTemplate = Substitute.For<IMailTemplate>();
            _organizationService = Substitute.For<IOrganizationService>();
            _bookServiceValidator = new BookServiceValidator();
            var asyncRunner = Substitute.For<IAsyncRunner>();
            _bookService = new BookService(uow, _appSettings, _roleService, _userService, _mailingService, _mailTemplate, _organizationService, _bookInfoService, _bookServiceValidator,
                _validationService, asyncRunner);
        }

        [Test]
        public async Task Should_Return_Correctly_Mapped_Book_Info_By_Isbn()
        {
            MockBookRetrieval();
            var expected = new RetrievedBookInfoDto
            {
                Author = "test",
                Url = "test",
                Title = "asd"
            };
            var result = await _bookService.FindBookByIsbnAsync("123", 2);
            ClassicAssert.AreEqual(expected.Title, result.Title);
            ClassicAssert.AreEqual(expected.Url, result.Url);
            ClassicAssert.AreEqual(expected.Author, result.Author);
        }

        [Test]
        public async Task Should_Return_Books_By_Office()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = 1, UserId = "testUserId" };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.AreEqual(res.ItemCount, 3);
            ClassicAssert.AreEqual(res.Entries.First().QuantityLeft, 1);
            ClassicAssert.AreEqual(res.Entries.First().Readers.First().Id, "testUserId");
            ClassicAssert.AreEqual("test1.jpg", res.Entries.First().Readers.First().PictureId);
            ClassicAssert.IsTrue(res.Entries.First().TakenByCurrentUser);
        }

        [Test]
        public async Task Should_Return_Correct_Books_By_Office_Search_Results()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = 1, UserId = "testUserId", SearchString = "search" };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.AreEqual(res.ItemCount, 1);
            ClassicAssert.AreEqual(res.Entries.First().Title, "Test2search");
        }

        [Test]
        public async Task Should_Return_Correct_Books_Off_All_Offices()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, Page = 1 };
            var res = await _bookService.GetBooksByOfficeAsync(options);

            ClassicAssert.AreEqual(res.ItemCount, 4);
        }
        [Test]
        public async Task Should_Return_The_Requested_Page_Size()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = 1, PageSize = 2, UserId = "testUserId" };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.AreEqual(3, res.ItemCount);
            ClassicAssert.AreEqual(2, res.PageSize);
            ClassicAssert.AreEqual(2, res.PageCount);
            ClassicAssert.AreEqual(2, res.Entries.Count());
        }

        [Test]
        public async Task Should_Skip_By_The_Requested_Page_Size()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = 2, PageSize = 2, UserId = "testUserId" };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.AreEqual(1, res.Entries.Count());
            ClassicAssert.AreEqual("Test3borrowed", res.Entries.First().Title);
        }

        [Test]
        public async Task Should_Fall_Back_To_Default_Page_Size_When_Unset()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = 1, UserId = "testUserId" };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.AreEqual(BusinessLayerConstants.BooksPerPage, res.PageSize);
        }

        [Test]
        public async Task Should_Clamp_An_Over_Large_Page_Size()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = 1, PageSize = int.MaxValue, UserId = "testUserId" };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.AreEqual(BusinessLayerConstants.MaxBooksPerPage, res.PageSize);
        }

        [Test]
        public async Task Should_Treat_A_Page_Below_The_First_As_The_First()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = 0, PageSize = 2, UserId = "testUserId" };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.AreEqual(2, res.Entries.Count());
        }

        [Test]
        public async Task Should_Report_The_First_Page_When_A_Page_Below_It_Was_Asked_For()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = 0, PageSize = 2, UserId = "testUserId" };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.AreEqual(1, res.Page);
        }

        [Test]
        public async Task Should_Not_Overflow_The_Skip_On_A_Far_Page()
        {
            MockBooksByOffice();
            // This page times the size exceeds int.MaxValue, which wrapped negative before the widening.
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = int.MaxValue, PageSize = BusinessLayerConstants.MaxBooksPerPage, UserId = "testUserId" };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.IsEmpty(res.Entries);
        }

        [Test]
        public async Task Should_Exclude_Fully_Borrowed_Books_When_Only_Available()
        {
            MockBooksByOffice();
            var options = new BooksByOfficeOptionsDto { OrganizationId = 2, OfficeId = 1, Page = 1, UserId = "testUserId", OnlyAvailable = true };
            var res = await _bookService.GetBooksByOfficeAsync(options);
            ClassicAssert.AreEqual(2, res.ItemCount);
            ClassicAssert.IsTrue(res.Entries.All(x => x.QuantityLeft > 0));
        }

        [Test]
        public async Task Should_Return_Correctly_Mapped_Book_Details_To_User()
        {
            MockGetBookDetails();
            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "testUser2"
            };
            var res = await _bookService.GetBookDetailsAsync(2, userOrg);
            ClassicAssert.AreEqual(2, res.BookLogs.Count());
            ClassicAssert.AreEqual(2, res.BookOfficeId);
            ClassicAssert.AreEqual(1, res.Id);
            ClassicAssert.AreEqual(1, res.BookLogs.First().LogId);
            ClassicAssert.AreEqual("name1 surname1", res.BookLogs.First().FullName);
            ClassicAssert.AreEqual("name1.jpg", res.BookLogs.First().PictureId);
            ClassicAssert.AreEqual(0, res.AvailableCount);
        }

        [Test]
        public async Task Should_Return_Available_Count_When_No_Books_Are_Borrowed()
        {
            MockGetBookDetails();
            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "testUser2"
            };
            var res = await _bookService.GetBookDetailsAsync(1, userOrg);
            ClassicAssert.AreEqual(2, res.AvailableCount);
            ClassicAssert.IsTrue(res.CanBeTaken);
        }

        [Test]
        public async Task Should_Set_CanBeTaken_True_When_Copies_Are_Available()
        {
            MockGetBookDetails();
            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "testUser2"
            };
            var res = await _bookService.GetBookDetailsAsync(1, userOrg);
            ClassicAssert.IsTrue(res.CanBeTaken);
        }

        [Test]
        public async Task Should_Return_Correctly_Mapped_Book_Details_To_Administrator()
        {
            MockGetBookDetails();
            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "testUser2"
            };
            var res = await _bookService.GetBookDetailsWithOfficesAsync(2, userOrg);
            ClassicAssert.AreEqual(2, res.QuantityByOffice.Count());

            var office1 = res.QuantityByOffice.First(x => x.OfficeId == 1);
            ClassicAssert.AreEqual(2, office1.BookQuantity);
            ClassicAssert.AreEqual(2, office1.AvailableCount);

            var office2 = res.QuantityByOffice.First(x => x.OfficeId == 2);
            ClassicAssert.AreEqual(2, office2.BookQuantity);
            ClassicAssert.AreEqual(0, office2.AvailableCount);
        }

        [Test]
        public async Task Should_Delete_Book_With_Its_Related_Entities()
        {
            MockDeleteBookEntities();
            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2
            };

            await _bookService.DeleteBookAsync(1, userOrg);
            _bookOfficesDbSet.Received(2).Remove(Arg.Any<BookOffice>());
        }

        [Test]
        public void Should_Throw_Exception_If_Book_Already_Exists()
        {
            Assert.Throws<BookException>(() => _bookServiceValidator.CheckIfBookAlreadyExists(true));
        }

        [Test]
        public void Should_Not_Throw_If_Book_Does_Not_Exist()
        {
            Assert.DoesNotThrow(() => _bookServiceValidator.CheckIfBookAlreadyExists(false));
        }

        [Test]
        public void Should_Throw_While_Creating_Book_With_Wrong_Offices_Provided()
        {
            Assert.Throws<ArgumentException>(() => _bookServiceValidator.CheckIfRequestedOfficesExist(false));
        }

        [Test]
        public void Should_Not_Throw_While_Creating_Book_With_Correct_Offices_Provided()
        {
            Assert.DoesNotThrow(() => _bookServiceValidator.CheckIfRequestedOfficesExist(true));
        }

        [Test]
        public async Task Should_Throw_On_Add_Book_If_Incorrect_Office_Is_Provided()
        {
            _booksDbSet.SetDbSetDataForAsync(new List<Book>());
            _officesDbSet.SetDbSetDataForAsync(new List<Office>());
            var newBookDto = new NewBookDto
            {
                Author = "test",
                Isbn = "123",
                OrganizationId = 2,
                Title = "test",
                QuantityByOffice = new List<NewBookQuantityDto>
                {
                    new NewBookQuantityDto
                    {
                        OfficeId = 1,
                        BookQuantity = 0
                    },
                    new NewBookQuantityDto
                    {
                        OfficeId = 2,
                        BookQuantity = 0
                    }
                },
                UserId = "testUserId"
            };

            await Assert.ThrowsAsync<ArgumentException>(async () => await _bookService.AddBookAsync(newBookDto));
        }

        [Test]
        public async Task Should_Throw_On_Add_Book_If_Quantity_Is_Zero()
        {
            _booksDbSet.SetDbSetDataForAsync(new List<Book>());

            var offices = new List<Office>
            {
                new Office
                {
                    Id = 1
                }
            };

            _officesDbSet.SetDbSetDataForAsync(offices);

            var newBookDto = new NewBookDto
            {
                Author = "test",
                Isbn = "123",
                OrganizationId = 2,
                Title = "test",
                QuantityByOffice = new List<NewBookQuantityDto>
                {
                    new NewBookQuantityDto
                    {
                        OfficeId = 1,
                        BookQuantity = 0
                    }
                },
                UserId = "testUserId"
            };

            await Assert.ThrowsAsync<BookException>(async () => await _bookService.AddBookAsync(newBookDto));
        }

        [Test]
        public void Should_Add_Correct_Data_To_Logs_On_Take_Book()
        {
            MockCreateNewBook();
            MockBooksByOffice();
            MockApplicationUsers();
            MockDeleteBookEntities();

            var takeBook = new BookTakeDto
            {
                ApplicationUserId = "testUser1",
                BookOfficeId = 1,
                OrganizationId = 2
            };

            _bookService.TakeBookAsync(takeBook);

            _bookLogsDbSet.Received().Add(Arg.Is<BookLog>(b => b.OrganizationId == 2 && b.ApplicationUserId == "testUser1" && b.OrganizationId == 2));
        }

        [Test]
        public async Task Should_Throw_On_Take_Book_When_No_Users_Exist()
        {
            MockBooksByOffice();

            _userDbSet.SetDbSetDataForAsync(new List<ApplicationUser>());
            var bookTake = new BookTakeDto
            {
                ApplicationUserId = "testUser1",
                BookOfficeId = 1,
                OrganizationId = 2
            };

            _validationService
                .When(x => x.ThrowIfUserDoesNotExist(null))
                .Do(_ => { throw new BookException("ThrowIfUserDoesNotExist"); });

            await Assert.ThrowsAsync<BookException>(async () => await _bookService.TakeBookAsync(bookTake));
        }

        [Test]
        public async Task Should_Create_New_Book_And_Book_Office()
        {
            MockCreateNewBook();
            var newBookDto = new NewBookDto
            {
                Author = "test",
                Isbn = "123",
                OrganizationId = 2,
                Title = "test",
                QuantityByOffice = new List<NewBookQuantityDto>
                {
                    new NewBookQuantityDto
                    {
                        OfficeId = 1,
                        BookQuantity = 0
                    },
                    new NewBookQuantityDto
                    {
                        OfficeId = 2,
                        BookQuantity = 5
                    }
                },
                UserId = "testUserId"
            };

            await _bookService.AddBookAsync(newBookDto);
            _booksDbSet.Received(1).Add(Arg.Any<Book>());
            _bookOfficesDbSet.Received(1).Add(Arg.Any<BookOffice>());
        }

        [Test]
        public async Task Should_Edit_Book_With_Quantities_In_Offices()
        {
            MockEditBook();
            var bookDto = new EditBookDto
            {
                OrganizationId = 2,
                Author = "test1",
                Id = 1,
                QuantityByOffice = new List<NewBookQuantityDto>
                {
                    new NewBookQuantityDto
                    {
                        BookQuantity = 0,
                        OfficeId = 1
                    },
                    new NewBookQuantityDto
                    {
                        BookQuantity = 50,
                        OfficeId = 2
                    }
                }
            };

            await _bookService.EditBookAsync(bookDto);
            var bookOffices = (await _booksDbSet.FirstAsync()).BookOffices;

            ClassicAssert.AreEqual(0, bookOffices.First(x => x.OfficeId == 1).Quantity);
            ClassicAssert.AreEqual(50, bookOffices.First(x => x.OfficeId == 2).Quantity);
            ClassicAssert.AreEqual("test1", _booksDbSet.First().Author);
        }

        [Test]
        public async Task Should_Report_Book_With_Generated_Email()
        {
            // Arrange
            MockBooksByOffice();
            MockApplicationUsers();

            var organizationId = 2;
            var bookOfficeId = 1;
            var userId = "testUser1";

            var reportedOfficeBook = new BookOffice
            {
                Id = bookOfficeId,
                BookId = 1,
                OfficeId = 1,
                OrganizationId = organizationId,
                Book = new Book
                {
                    Id = 1,
                    Title = "Test Book",
                    Author = "Test Author",
                    OrganizationId = organizationId
                }
            };

            var bookReport = new BookReportDto
            {
                BookOfficeId = bookOfficeId,
                Report = "Book is damaged",
                Comment = "Pages are torn"
            };

            var userOrg = new UserAndOrganizationDto
            {
                UserId = userId,
                OrganizationId = organizationId
            };

            var organization = new Organization
            {
                Id = organizationId,
                ShortName = "TestOrg"
            };

            var adminEmails = new List<string> { "admin@test.com" };
            var expectedEmailContent = "<html>Book Report Email</html>";

            _bookOfficesDbSet.SetDbSetDataForAsync(new List<BookOffice> { reportedOfficeBook });

            _userService.GetApplicationUserAsync(userId)
                .Returns(Task.FromResult(new ApplicationUser { Id = userId, FirstName = "Test", LastName = "User" }));

            _roleService.GetAdministrationRoleEmailsAsync(organizationId)
                .Returns(Task.FromResult<IList<string>>(adminEmails));

            _organizationService.GetOrganizationByIdAsync(organizationId)
                .Returns(Task.FromResult(organization));

            _appSettings.UserNotificationSettingsUrl("TestOrg")
                .Returns("http://settings.test.com");

            _appSettings.BookUrl("TestOrg", bookOfficeId, 1)
                .Returns("http://books.test.com/1");

            _mailTemplate.GenerateAsync(
                Arg.Any<BookReportEmailTemplateViewModel>(),
                Arg.Any<string>())
                .Returns(Task.FromResult(expectedEmailContent));

            // Act
            await _bookService.ReportBookAsync(bookReport, userOrg);

            // Assert
            await _mailTemplate.Received(1)
                .GenerateAsync(
                    Arg.Any<BookReportEmailTemplateViewModel>(),
                    Arg.Any<string>());

            await _mailingService.Received(1)
                .SendEmailAsync(Arg.Is<EmailDto>(email =>
                    email.Receivers.SequenceEqual(adminEmails) &&
                    email.Body == expectedEmailContent));
        }

        #region Mocks

        private void MockCreateNewBook()
        {
            var offices = new List<Office>
            {
                new Office
                {
                    Id = 1,
                    OrganizationId = 2
                },
                new Office
                {
                    Id = 2,
                    OrganizationId = 2
                }
            }.AsQueryable();

            var books = new List<Book>
            {
                new Book
                {
                    Id = 1,
                    Title = "asd",
                    Code = "123213",
                    OrganizationId = 2
                }
            }.AsQueryable();

            _booksDbSet.SetDbSetDataForAsync(books);
            _officesDbSet.SetDbSetDataForAsync(offices);
        }

        private void MockApplicationUsers()
        {
            var user1 = new ApplicationUser
            {
                Id = "testUser1",
                FirstName = "name1",
                LastName = "surname1"
            };

            var user2 = new ApplicationUser
            {
                Id = "testUser2",
                FirstName = "name2",
                LastName = "surname2"
            };

            var applicationUsers = new List<ApplicationUser>
            {
                user1,
                user2
            };

            _userDbSet.SetDbSetDataForAsync(applicationUsers);
        }

        private void MockEditBook()
        {
            var offices = new List<Office>
            {
                new Office
                {
                    Id = 1,
                    OrganizationId = 2
                },
                new Office
                {
                    Id = 2,
                    OrganizationId = 2
                }
            }.AsQueryable();

            var books = new List<Book>
            {
                new Book
                {
                    Id = 1,
                    Title = "asd",
                    Code = "123213",
                    OrganizationId = 2,
                    BookOffices = new List<BookOffice>
                    {
                        new BookOffice
                        {
                            Id = 1,
                            OfficeId = 1,
                            OrganizationId = 2,
                            Quantity = 20,
                            BookId = 1
                        }
                    }
                }
            }.AsQueryable();

            _booksDbSet.SetDbSetDataForAsync(books);
            _officesDbSet.SetDbSetDataForAsync(offices);
        }

        private void MockDeleteBookEntities()
        {
            var book1 = new Book
            {
                Author = "test1",
                Id = 1,
                OrganizationId = 2,
                Title = "test1"
            };

            var bookLogs1 = new List<BookLog>
            {
                new BookLog
                {
                    OrganizationId = 2,
                    BookOfficeId = 1,
                    Id = 1,
                    Returned = null
                },
                new BookLog
                {
                    OrganizationId = 2,
                    BookOfficeId = 2,
                    Returned = null
                }
            };

            var bookOffice = new List<BookOffice>
            {
                new BookOffice
                {
                    Id = 1,
                    OrganizationId = 2,
                    BookLogs = new List<BookLog>(),
                    Book = book1,
                    BookId = 1,
                    Quantity = 2
                },
                new BookOffice
                {
                    Id = 2,
                    OrganizationId = 2,
                    BookLogs = bookLogs1,
                    Book = book1,
                    BookId = 1,
                    Quantity = 2
                }
            };

            _bookOfficesDbSet.SetDbSetDataForAsync(bookOffice.AsQueryable());
        }

        private void MockGetBookDetails()
        {
            var user1 = new ApplicationUser
            {
                Id = "testUser1",
                FirstName = "name1",
                LastName = "surname1",
                PictureId = "name1.jpg"
            };

            var user2 = new ApplicationUser
            {
                Id = "testUser2",
                FirstName = "name2",
                LastName = "surname2"
            };

            var office1 = new Office
            {
                Id = 1,
                Name = "Office1",
                OrganizationId = 2
            };

            var book1 = new Book
            {
                Author = "test1",
                Id = 1,
                OrganizationId = 2,
                Title = "test1"
            };

            var bookLogs1 = new List<BookLog>
            {
                new BookLog
                {
                    OrganizationId = 2,
                    ApplicationUserId = "testUser1",
                    BookOfficeId = 1,
                    Id = 1,
                    Returned = null,
                    ApplicationUser = user1
                },
                new BookLog
                {
                    OrganizationId = 2,
                    ApplicationUserId = "testUser2",
                    BookOfficeId = 2,
                    Returned = null,
                    ApplicationUser = user2
                }
            };

            var bookOffice = new List<BookOffice>
            {
                new BookOffice
                {
                    Id = 1,
                    OrganizationId = 2,
                    OfficeId = 1,
                    BookLogs = new List<BookLog>(),
                    Book = book1,
                    Office = office1,
                    BookId = 1,
                    Quantity = 2
                },
                new BookOffice
                {
                    Id = 2,
                    OrganizationId = 2,
                    OfficeId = 2,
                    BookLogs = bookLogs1,
                    Book = book1,
                    Office = office1,
                    BookId = 1,
                    Quantity = 2
                }
            };

            _bookOfficesDbSet.SetDbSetDataForAsync(bookOffice.AsQueryable());
        }

        private void MockBookRetrieval()
        {
            _booksDbSet.SetDbSetDataForAsync(new List<Book>().AsQueryable());
            _bookInfoService.FindBookByIsbnAsync("123").Returns(Task.FromResult(new ExternalBookInfo { Author = "test", Url = "test", Title = "asd" }));
        }

        private void MockBooksByOffice()
        {
            var book1 = new Book
            {
                Id = 1,
                Author = "Test1",
                OrganizationId = 2,
                Title = "Test1"
            };

            var book2 = new Book
            {
                Id = 2,
                Author = "Test2",
                OrganizationId = 2,
                Title = "Test2search"
            };

            var book3 = new Book
            {
                Id = 3,
                Author = "Test3",
                OrganizationId = 2,
                Title = "Test3borrowed"
            };

            var office1 = new Office
            {
                Id = 1,
                Name = "Test1",
                OrganizationId = 2
            };

            var office2 = new Office
            {
                Id = 2,
                Name = "Test2",
                OrganizationId = 2
            };

            var user = new ApplicationUser
            {
                FirstName = "Test1",
                LastName = "Test1",
                Id = "testUserId",
                PictureId = "test1.jpg"
            };

            var booksOfficeList = new List<BookOffice>
            {
                new BookOffice
                {
                    BookId = 1,
                    Book = book1,
                    OfficeId = 1,
                    Office = office1,
                    BookLogs = new List<BookLog>
                    {
                        new BookLog
                        {
                            Id = 1,
                            Returned = null,
                            OrganizationId = 2,
                            ApplicationUserId = "testUserId",
                            ApplicationUser = user
                        },
                        new BookLog
                        {
                            Id = 2,
                            Returned = DateTime.UtcNow,
                            OrganizationId = 2,
                            ApplicationUserId = "testUserId",
                            ApplicationUser = user
                        }
                    },
                    Quantity = 2,
                    OrganizationId = 2
                },
                new BookOffice
                {
                    BookId = 2,
                    Book = book2,
                    OfficeId = 2,
                    Office = office2,
                    BookLogs = new List<BookLog>
                    {
                        new BookLog
                        {
                            Id = 3,
                            Returned = null,
                            OrganizationId = 2,
                            ApplicationUserId = "testUserId",
                            ApplicationUser = user
                        },
                        new BookLog
                        {
                            Id = 4,
                            Returned = DateTime.UtcNow,
                            OrganizationId = 2,
                            ApplicationUserId = "testUserId",
                            ApplicationUser = user
                        }
                    },
                    Quantity = 2,
                    OrganizationId = 2
                },
                new BookOffice
                {
                    BookId = 2,
                    Book = book2,
                    OfficeId = 1,
                    Office = office2,
                    BookLogs = new List<BookLog>(),
                    Quantity = 3,
                    OrganizationId = 2
                },
                new BookOffice
                {
                    BookId = 3,
                    Book = book3,
                    OfficeId = 1,
                    Office = office1,
                    BookLogs = new List<BookLog>
                    {
                        new BookLog
                        {
                            Id = 5,
                            Returned = null,
                            OrganizationId = 2,
                            ApplicationUserId = "testUserId",
                            ApplicationUser = user
                        }
                    },
                    Quantity = 1,
                    OrganizationId = 2
                }
            };
            _bookOfficesDbSet.SetDbSetDataForAsync(booksOfficeList.AsQueryable());
        }

        #endregion
    }
}
