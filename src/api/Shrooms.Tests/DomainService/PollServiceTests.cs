using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.DataTransferObjects.Models.Polls;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.DataLayer.EntityModels.Models.Polls;
using Shrooms.Domain.Services.Polls;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.Wall;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class PollServiceTests
    {
        private const string Voter = "voter";

        private ShroomsDbContext _dbContext;
        private IWallService _wallService;
        private IRoleService _roleService;
        private PollService _pollService;

        [SetUp]
        public void TestInitializer()
        {
            var options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options;
            _dbContext = new ShroomsDbContext(options);

            _dbContext.Set<Organization>().Add(new Organization
            {
                Id = 1,
                ShortName = "Test",
                Name = "TestOrg",
                WelcomeEmail = "Welcome"
            });
            _dbContext.SaveChanges(false);

            _wallService = Substitute.For<IWallService>();

            _roleService = Substitute.For<IRoleService>();
            Expression<Func<ApplicationUser, bool>> everyUser = user => true;
            _roleService.ExcludeUsersWithRole(Arg.Any<string>()).Returns(everyUser);

            _pollService = new PollService(new UnitOfWork2(_dbContext), _wallService, _roleService);
        }

        [TearDown]
        public void TearDown()
        {
            _dbContext.Dispose();
        }

        [Test]
        public async Task Should_Persist_The_Wall_Membership_Staged_While_Voting()
        {
            var poll = await AddPollAsync(isAnonymous: false);

            // The real WallService only stages the row, it never saves. VoteAsync has to run its own
            // save afterwards, otherwise the membership dies with the context.
            _wallService
                .AddMemberToWallsAsync(Voter, Arg.Any<List<int>>())
                .Returns(Task.CompletedTask)
                .AndDoes(_ => _dbContext.Set<WallMember>().Add(new WallMember
                {
                    UserId = Voter,
                    WallId = poll.WallId,
                    AppNotificationsEnabled = true,
                    EmailNotificationsEnabled = true
                }));

            await _pollService.VoteAsync(BuildVote(poll));

            var member = await _dbContext.Set<WallMember>()
                .FirstOrDefaultAsync(entity => entity.WallId == poll.WallId && entity.UserId == Voter);

            Assert.That(member, Is.Not.Null);
            Assert.That(member.Created, Is.Not.EqualTo(default(DateTime)));
        }

        [Test]
        public async Task Should_Not_Join_The_Wall_When_The_Poll_Is_Anonymous()
        {
            var poll = await AddPollAsync(isAnonymous: true);

            await _pollService.VoteAsync(BuildVote(poll));

            await _wallService
                .DidNotReceive()
                .AddMemberToWallsAsync(Arg.Any<string>(), Arg.Any<List<int>>());

            var answers = await _dbContext.Set<PollAnswer>().Where(a => a.PollId == poll.Id).ToListAsync();
            Assert.That(answers, Is.Not.Empty);
            Assert.That(answers.All(answer => answer.ApplicationUserId == null), Is.True);
        }

        [Test]
        public async Task Should_Reject_A_Second_Vote_From_The_Same_User()
        {
            var poll = AddPollAsync(isAnonymous: false).GetAwaiter().GetResult();

            _pollService.VoteAsync(BuildVote(poll)).GetAwaiter().GetResult();

            var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
                await _pollService.VoteAsync(BuildVote(poll)));

            Assert.That(exception.Message, Is.EqualTo("You have already voted in this poll."));
        }

        [Test]
        public async Task Should_Replace_The_Previous_Answers_When_The_Poll_Allows_Vote_Changes()
        {
            var poll = await AddPollAsync(isAnonymous: false, allowVoteChange: true);
            var question = poll.Questions.First();
            var optionB = question.Options.Last();

            await _pollService.VoteAsync(BuildVote(poll));
            await _pollService.VoteAsync(BuildVote(poll, optionB.Id));

            var answers = await _dbContext.Set<PollAnswer>().Where(a => a.PollId == poll.Id).ToListAsync();
            var participants = await _dbContext.Set<PollParticipant>().CountAsync(p => p.PollId == poll.Id);

            Assert.That(answers.Select(answer => answer.PollOptionId), Is.EqualTo(new[] { optionB.Id }));
            Assert.That(participants, Is.EqualTo(1));
            await _wallService.Received(1).AddMemberToWallsAsync(Voter, Arg.Any<List<int>>());
        }

        [Test]
        public void Should_Reject_A_Second_Vote_On_An_Anonymous_Poll_Even_When_Vote_Changes_Are_Allowed()
        {
            var poll = AddPollAsync(isAnonymous: true, allowVoteChange: true).GetAwaiter().GetResult();

            _pollService.VoteAsync(BuildVote(poll)).GetAwaiter().GetResult();

            Assert.ThrowsAsync<ArgumentException>(async () => await _pollService.VoteAsync(BuildVote(poll)));
        }

        [Test]
        public async Task Should_Not_Allow_Vote_Changes_On_An_Anonymous_Poll()
        {
            var created = await _pollService.CreateAsync(new CreatePollDto
            {
                Title = "Title",
                IsAnonymous = true,
                AllowVoteChange = true,
                Deadline = DateTime.UtcNow.AddDays(1),
                Publish = true,
                UserId = "author",
                OrganizationId = 1,
                Questions = new List<CreatePollQuestionDto>
                {
                    new CreatePollQuestionDto
                    {
                        Text = "Question",
                        Options = new List<CreatePollOptionDto>
                        {
                            new CreatePollOptionDto { Text = "A" },
                            new CreatePollOptionDto { Text = "B" }
                        }
                    }
                }
            }, canManage: true);

            Assert.That(created.AllowVoteChange, Is.False);
        }

        [Test]
        public async Task Should_Rename_The_Wall_When_The_Poll_Is_Renamed()
        {
            var poll = await AddPollAsync(isAnonymous: false);

            await _pollService.UpdateAsync(new UpdatePollDto
            {
                Id = poll.Id,
                UserId = "author",
                OrganizationId = 1,
                Title = "New title",
                Description = "New description",
                Deadline = poll.Deadline,
                Questions = new List<CreatePollQuestionDto>
                {
                    new CreatePollQuestionDto
                    {
                        Text = "Question",
                        Options = new List<CreatePollOptionDto>
                        {
                            new CreatePollOptionDto { Text = "A" },
                            new CreatePollOptionDto { Text = "B" }
                        }
                    }
                }
            }, canManage: true);

            var wall = await _dbContext.Set<Wall>().FirstAsync(entity => entity.Id == poll.WallId);

            Assert.Multiple(() =>
            {
                Assert.That(wall.Name, Is.EqualTo("New title"));
                Assert.That(wall.Description, Is.EqualTo("New description"));
            });
        }

        [Test]
        public async Task Should_Store_Answer_Links_Trimmed_And_Blank_Ones_As_Null()
        {
            var poll = await AddPollAsync(isAnonymous: false);

            await _pollService.UpdateAsync(BuildUpdate(poll, " https://example.com/a ", "  "), canManage: true);

            var urls = await OptionUrlsAsync(poll);

            Assert.That(urls, Is.EqualTo(new[] { "https://example.com/a", null }));
        }

        [TestCase("javascript:alert(1)")]
        [TestCase("example.com")]
        [TestCase("ftp://example.com")]
        public async Task Should_Reject_An_Answer_Link_That_Is_Not_An_Http_Address(string url)
        {
            var poll = await AddPollAsync(isAnonymous: false);

            var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
                await _pollService.UpdateAsync(BuildUpdate(poll, url, null), canManage: true));

            Assert.That(exception.Message, Is.EqualTo("An answer link must be a full http(s) address."));
        }

        [Test]
        public async Task Should_Report_Missing_Answers_When_A_Question_Has_No_Options()
        {
            var poll = await AddPollAsync(isAnonymous: false);
            var update = BuildUpdate(poll, null, null);
            update.Questions[0].Options = null;

            var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
                await _pollService.UpdateAsync(update, canManage: true));

            Assert.That(exception.Message, Is.EqualTo("Every question needs at least two answers."));
        }

        [Test]
        public async Task Should_Update_Answer_Links_After_Voting_Has_Started()
        {
            var poll = await AddPollAsync(isAnonymous: false);
            await _pollService.VoteAsync(BuildVote(poll));
            var optionIds = poll.Questions.First().Options.Select(option => option.Id).ToList();

            await _pollService.UpdateAsync(BuildUpdate(poll, null, "https://example.com/b"), canManage: true);

            var options = await _dbContext.Set<PollOption>().OrderBy(option => option.Order).ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(options.Select(option => option.Id), Is.EqualTo(optionIds));
                Assert.That(options.Select(option => option.Url), Is.EqualTo(new[] { null, "https://example.com/b" }));
                Assert.That(options.Select(option => option.ModifiedBy), Is.EqualTo(new[] { null, "author" }));
            });
        }

        [Test]
        public async Task Should_Let_The_Owner_Allow_Vote_Changes_After_Voting_Has_Started()
        {
            var poll = await AddPollAsync(isAnonymous: false);
            await _pollService.VoteAsync(BuildVote(poll));

            var update = BuildUpdate(poll, null, null);
            update.AllowVoteChange = true;
            await _pollService.UpdateAsync(update, canManage: true);

            await _pollService.VoteAsync(BuildVote(poll, poll.Questions.First().Options.Last().Id));

            var saved = await _dbContext.Set<Poll>().SingleAsync(entity => entity.Id == poll.Id);
            Assert.That(saved.AllowVoteChange, Is.True);
        }

        [Test]
        public async Task Should_Keep_The_Vote_Change_Setting_When_An_Update_Leaves_It_Out()
        {
            var poll = await AddPollAsync(isAnonymous: false, allowVoteChange: true);

            await _pollService.UpdateAsync(BuildUpdate(poll, null, null), canManage: true);

            var saved = await _dbContext.Set<Poll>().SingleAsync(entity => entity.Id == poll.Id);
            Assert.That(saved.AllowVoteChange, Is.True);
        }

        [Test]
        public async Task Should_Not_Allow_Vote_Changes_When_An_Anonymous_Poll_Is_Updated()
        {
            var poll = await AddPollAsync(isAnonymous: true);

            var update = BuildUpdate(poll, null, null);
            update.AllowVoteChange = true;
            await _pollService.UpdateAsync(update, canManage: true);

            var saved = await _dbContext.Set<Poll>().SingleAsync(entity => entity.Id == poll.Id);
            Assert.That(saved.AllowVoteChange, Is.False);
        }

        private static UpdatePollDto BuildUpdate(Poll poll, string urlA, string urlB)
        {
            return new UpdatePollDto
            {
                Id = poll.Id,
                UserId = "author",
                OrganizationId = 1,
                Title = poll.Title,
                IsAnonymous = poll.IsAnonymous,
                Deadline = poll.Deadline,
                Questions = new List<CreatePollQuestionDto>
                {
                    new CreatePollQuestionDto
                    {
                        Text = "Question",
                        Options = new List<CreatePollOptionDto>
                        {
                            new CreatePollOptionDto { Text = "A", Url = urlA },
                            new CreatePollOptionDto { Text = "B", Url = urlB }
                        }
                    }
                }
            };
        }

        private async Task<List<string>> OptionUrlsAsync(Poll poll)
        {
            return await _dbContext.Set<PollOption>()
                .Where(option => option.Question.PollId == poll.Id)
                .OrderBy(option => option.Order)
                .Select(option => option.Url)
                .ToListAsync();
        }

        private async Task<Poll> AddPollAsync(bool isAnonymous, bool allowVoteChange = false)
        {
            var wall = new Wall
            {
                Name = "Poll wall",
                OrganizationId = 1,
                Type = WallType.Polls,
                Access = WallAccess.Private
            };

            _dbContext.Set<Wall>().Add(wall);
            await _dbContext.SaveChangesAsync("author");

            var poll = new Poll
            {
                OrganizationId = 1,
                Title = "Title",
                IsAnonymous = isAnonymous,
                AllowVoteChange = allowVoteChange,
                Deadline = DateTime.UtcNow.AddDays(1),
                State = PollState.Published,
                WallId = wall.Id,
                CreatedBy = "author",
                Questions = new List<PollQuestion>
                {
                    new PollQuestion
                    {
                        Text = "Question",
                        Order = 0,
                        Options = new List<PollOption>
                        {
                            new PollOption { Text = "A", Order = 0 },
                            new PollOption { Text = "B", Order = 1 }
                        }
                    }
                }
            };

            _dbContext.Set<Poll>().Add(poll);
            await _dbContext.SaveChangesAsync(false);

            return poll;
        }

        private static PollVoteDto BuildVote(Poll poll, int? optionId = null)
        {
            var question = poll.Questions.First();

            return new PollVoteDto
            {
                PollId = poll.Id,
                UserId = Voter,
                OrganizationId = 1,
                Answers = new List<PollQuestionAnswerDto>
                {
                    new PollQuestionAnswerDto
                    {
                        QuestionId = question.Id,
                        OptionIds = new List<int> { optionId ?? question.Options.First().Id }
                    }
                }
            };
        }
    }
}
