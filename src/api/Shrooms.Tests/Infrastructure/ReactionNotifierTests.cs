using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Domain.Services.Wall;
using Shrooms.Presentation.Api.BackgroundWorkers;
using Shrooms.Presentation.Common.Hubs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class ReactionNotifierTests
    {
        private const int WallId = 7;
        private const int PostId = 42;
        private const int OrganizationId = 2;

        // The hub keeps its connections in a static dictionary, so each test uses its own organization.
        private string _organizationName;
        private List<NotificationHub> _connectedHubs;
        private IWallService _wallService;
        private IHubClients _clients;
        private IClientProxy _clientProxy;
        private List<string> _receivingConnections;
        private ReactionNotifier _notifier;

        [SetUp]
        public void TestInitializer()
        {
            _organizationName = Guid.NewGuid().ToString();
            _connectedHubs = new List<NotificationHub>();
            _receivingConnections = null;

            _wallService = Substitute.For<IWallService>();
            _clientProxy = Substitute.For<IClientProxy>();
            _clients = Substitute.For<IHubClients>();
            _clients.Clients(Arg.Do<IReadOnlyList<string>>(ids => _receivingConnections = ids.ToList())).Returns(_clientProxy);

            var hubContext = Substitute.For<IHubContext<NotificationHub>>();
            hubContext.Clients.Returns(_clients);

            _notifier = new ReactionNotifier(_wallService, hubContext);
        }

        [TearDown]
        public async Task Disconnect()
        {
            foreach (var hub in _connectedHubs)
            {
                await hub.OnDisconnectedAsync(null);
                hub.Dispose();
            }
        }

        [Test]
        public async Task Should_Tell_Wall_Members_And_The_Person_Who_Reacted_Which_Post_Changed()
        {
            await ConnectAsync("reactor", "reactor-tab-1");
            await ConnectAsync("reactor", "reactor-tab-2");
            await ConnectAsync("member", "member-tab");
            await ConnectAsync("outsider", "outsider-tab");
            _wallService.GetWallMembersIdsAsync(WallId, Arg.Any<UserAndOrganizationDto>()).Returns(new[] { "member" });

            await NotifyAsync("reactor");

            Assert.That(_receivingConnections, Is.EquivalentTo(new[] { "reactor-tab-1", "reactor-tab-2", "member-tab" }));
            await _clientProxy.Received(1).SendCoreAsync(
                "postUpdated",
                Arg.Is<object[]>(args => args.Length == 1 && (int)args[0] == PostId),
                Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Should_Not_Reach_A_Member_Connected_To_Another_Organization()
        {
            await ConnectAsync("member", "same-organization-tab");
            await ConnectAsync("member", "other-organization-tab", Guid.NewGuid().ToString());
            _wallService.GetWallMembersIdsAsync(WallId, Arg.Any<UserAndOrganizationDto>()).Returns(new[] { "member" });

            await NotifyAsync("reactor");

            Assert.That(_receivingConnections, Is.EqualTo(new[] { "same-organization-tab" }));
        }

        private Task NotifyAsync(string userId)
        {
            return _notifier.NotifyAboutReactionAsync(
                new PostReactionChangedDto { WallId = WallId, PostId = PostId },
                new UserAndOrganizationHubDto { UserId = userId, OrganizationId = OrganizationId, OrganizationName = _organizationName });
        }

        private async Task ConnectAsync(string userId, string connectionId, string organizationName = null)
        {
            var context = Substitute.For<HubCallerContext>();
            context.ConnectionId.Returns(connectionId);
            context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, userId),
                new Claim(WebApiConstants.ClaimOrganizationId, OrganizationId.ToString()),
                new Claim(WebApiConstants.ClaimOrganizationName, organizationName ?? _organizationName)
            })));

            var hub = new NotificationHub { Context = context };
            _connectedHubs.Add(hub);
            await hub.OnConnectedAsync();
        }
    }
}
