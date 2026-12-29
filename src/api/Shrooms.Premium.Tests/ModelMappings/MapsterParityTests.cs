using System;
using System.Collections.Generic;
using System.Linq;
using AutoMapper;
using Mapster;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.ViewModels;
using Shrooms.DataLayer.EntityModels.Models.Committee;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Premium.DataTransferObjects.Models.Books.BooksByOffice;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.DataTransferObjects.Models.LazyPaged;
using Shrooms.Premium.Presentation.WebViewModels.Book.BooksByOffice;
using Shrooms.Premium.Presentation.WebViewModels.Committees;
using Shrooms.Premium.Presentation.WebViewModels.Events;
using Shrooms.Premium.Presentation.WebViewModels.ServiceRequests;
using Shrooms.Premium.Presentation.WebViewModels.Wall.Posts;
using Shrooms.Presentation.ModelMappings;
using Shrooms.Presentation.ModelMappings.MapsterSetup;
using CoreEntities = Shrooms.DataLayer.EntityModels.Models;
using CoreWebViewModels = Shrooms.Presentation.WebViewModels.Models;

namespace Shrooms.Premium.Tests.ModelMappings
{
    /// <summary>
    /// Gate for the AutoMapper to Mapster migration: every map translated to Mapster must produce what AutoMapper produces
    /// today, and the maps left to Mapster's conventions that still differ are listed exactly. The Check_ tests cover the
    /// check itself on small hand-made configs.
    /// </summary>
    [TestFixture]
    public class MapsterParityTests
    {
        // Samples on top of the generated ones: for a source that cannot be generated (abstract types), for values AutoMapper
        // needs in a certain shape (strings it parses as JSON or time zone ids), for the branches of conditional maps, and for
        // self-referencing maps whose cycle the generated sample cannot close. The check says when a map needs one.
        internal static readonly Dictionary<(Type Source, Type Destination), Func<object>[]> HandWrittenSamples = new()
        {
            // AutoMapper has no LikeViewModel -> LikesCollection map, so only a comment without likes maps.
            [(typeof(CoreWebViewModels.CommentViewModel), typeof(Comment))] = new Func<object>[]
            {
                () => Filled<CoreWebViewModels.CommentViewModel>(c => c.Likes = null)
            },
            // AutoMapper has no ApplicationUserMinimalViewModel -> ApplicationUser map, so only a committee without people maps.
            [(typeof(CommitteeViewModel), typeof(Committee))] = new Func<object>[]
            {
                () => Filled<CommitteeViewModel>(c => (c.Members, c.Leads, c.Delegates) = (null, null, null))
            },
            [(typeof(CommitteePostViewModel), typeof(Committee))] = new Func<object>[]
            {
                () => Filled<CommitteePostViewModel>(c => (c.Members, c.Leads, c.Delegates) = (null, null, null))
            },
            // AutoMapper has no LikeDto -> UserViewModel map, so only a post without likes maps.
            [(typeof(PostDto), typeof(EventPostViewModel))] = new Func<object>[]
            {
                () => Filled<PostDto>(p => p.Likes = null)
            },
            // The source is an interface. The PageCount that disagrees with the other members shows it is copied from the
            // source, not computed by the constructor; null Entries come out as [].
            [(typeof(ILazyPaged<BooksByOfficeDto>), typeof(LazyPaged<BooksByOfficeViewModel>))] = new Func<object>[]
            {
                () => new LazyPaged<BooksByOfficeDto>(
                    new[] { (BooksByOfficeDto)MappingSamples.Fill(typeof(BooksByOfficeDto)), (BooksByOfficeDto)MappingSamples.Fill(typeof(BooksByOfficeDto), "second") },
                    2,
                    10,
                    25) { PageCount = 7 },
                () => new LazyPaged<BooksByOfficeDto>(null, 1, 10, 0)
            },
            // Offices.Value is a JSON array of office ids, which both maps parse; a null Value maps to no ids.
            [(typeof(EventListItemDto), typeof(EventListItemViewModel))] = new Func<object>[]
            {
                () => Filled<EventListItemDto>(e => e.Offices.Value = "[\"1\",\"2\"]"),
                () => Filled<EventListItemDto>(e => e.Offices.Value = "[]"),
                () => Filled<EventListItemDto>(e => e.Offices.Value = null)
            },
            [(typeof(EventEditDetailsDto), typeof(EventEditDetailsViewModel))] = new Func<object>[]
            {
                () => Filled<EventEditDetailsDto>(e => e.Offices.Value = "[\"1\",\"2\"]"),
                () => Filled<EventEditDetailsDto>(e => e.Offices.Value = "[]"),
                () => Filled<EventEditDetailsDto>(e => e.Offices.Value = null)
            },
            // The ShowIf branches the generated samples miss: a condition named only by the option's client id.
            [(typeof(EventQuestionStructureDto), typeof(EventQuestionViewModel))] = new Func<object>[]
            {
                () => Filled<EventQuestionStructureDto>(q => q.ShowIfOptionId = null),
                () => Filled<EventQuestionStructureDto>(q => (q.ShowIfOptionId, q.ShowIfOptionClientId) = (null, null))
            },
            // A present but empty ShowIf falls back to the ShowIfOptionId scalar; one with only a client id keeps it.
            [(typeof(EventQuestionViewModel), typeof(EventQuestionStructureDto))] = new Func<object>[]
            {
                () => Filled<EventQuestionViewModel>(q => q.ShowIf = new EventQuestionConditionViewModel()),
                () => Filled<EventQuestionViewModel>(q => q.ShowIf.OptionId = null),
                () => Filled<EventQuestionViewModel>(q => q.ShowIf = null)
            },
            // The Local* dates convert through the responsible user's time zone (UserSettings.TimeZone), and OfficeIds parses
            // Offices as JSON.
            [(typeof(Event), typeof(Event))] = new Func<object>[]
            {
                () => Filled<Event>(e => (e.ResponsibleUser.GetOrCreateSettings().TimeZone, e.Offices) = ("FLE Standard Time", "[\"1\",\"2\"]")),
                () => Filled<Event>(e => (e.ResponsibleUser, e.Offices) = (null, null))
            },
            // AbstractClassifier is abstract, so the source is a Language. Children point back to their Parent: a cycle.
            [(typeof(CoreEntities.AbstractClassifier), typeof(CoreWebViewModels.AbstractClassifierViewModel))] = new Func<object>[]
            {
                ClassifierWithChild
            },
            [(typeof(CoreEntities.AbstractClassifier), typeof(CoreWebViewModels.PostModels.AbstractClassifierPostViewModel))] = new Func<object>[]
            {
                ClassifierWithChild
            },
            // AbstractViewModel.Id is an int, which AutoMapper parses from the user's string Id.
            [(typeof(CoreEntities.ApplicationUser), typeof(AbstractViewModel))] = new Func<object>[]
            {
                () => Filled<CoreEntities.ApplicationUser>(u => u.Id = "42")
            },
            // The members below have no AutoMapper map for their type, so AutoMapper only maps a source without them.
            [(typeof(CoreWebViewModels.Certificate.CertificateViewModel), typeof(CoreEntities.Certificate))] = new Func<object>[]
            {
                () => Filled<CoreWebViewModels.Certificate.CertificateViewModel>(c => (c.Parent, c.Children) = (null, null))
            },
            [(typeof(CoreEntities.Certificate), typeof(CoreWebViewModels.Certificate.CertificatePostViewModel))] = new Func<object>[]
            {
                () => Filled<CoreEntities.Certificate>(c => c.Exams = null)
            },
            [(typeof(CoreWebViewModels.PostModels.FloorPostViewModel), typeof(CoreEntities.Floor))] = new Func<object>[]
            {
                () => Filled<CoreWebViewModels.PostModels.FloorPostViewModel>(f => f.Rooms = null)
            },
            // A user in the room points back to it: a cycle.
            [(typeof(CoreWebViewModels.RoomViewModel), typeof(CoreEntities.Room))] = new Func<object>[]
            {
                () => Filled<CoreWebViewModels.RoomViewModel>(r => r.Floor = null),
                () => RoomWithUser().Room
            },
            [(typeof(CoreEntities.Room), typeof(CoreWebViewModels.PostModels.RoomPostViewModel))] = new Func<object>[]
            {
                () => Filled<CoreEntities.Room>(r => (r.Floor, r.RoomType) = (null, null))
            },
            [(typeof(CoreWebViewModels.PostModels.QualificationLevelPostViewModel), typeof(CoreEntities.QualificationLevel))] = new Func<object>[]
            {
                () => Filled<CoreWebViewModels.PostModels.QualificationLevelPostViewModel>(q => q.ApplicationUsers = null)
            },
            [(typeof(CoreWebViewModels.ChangeProfile.ChangeProfileInfoViewModel), typeof(CoreEntities.ApplicationUser))] = new Func<object>[]
            {
                () => Filled<CoreWebViewModels.ChangeProfile.ChangeProfileInfoViewModel>(u => u.Skills = null)
            },
            [(typeof(CoreWebViewModels.ApplicationUserViewModel), typeof(CoreEntities.ApplicationUser))] = new Func<object>[]
            {
                () => Filled<CoreWebViewModels.ApplicationUserViewModel>(u => u.Room.Floor = null),
                () => RoomWithUser().User
            },
            [(typeof(UserKudosInformationDto), typeof(CoreWebViewModels.Users.Kudos.UserKudosInformationViewModel))] = new Func<object>[]
            {
                () => Filled<UserKudosInformationDto>(k => k.Sender = null)
            },
            [(typeof(CoreEntities.ServiceRequest), typeof(ServiceRequestViewModel))] = new Func<object>[]
            {
                () => Filled<CoreEntities.ServiceRequest>(r => (r.CategoryName, r.Status.Title, r.CoachDecision, r.Employee.Manager) = (BusinessLayerConstants.AdditionalHardwareServiceCategory, "Open", null, new CoreEntities.ApplicationUser())),
                () => Filled<CoreEntities.ServiceRequest>(r => (r.CategoryName, r.Status, r.Employee, r.CoachDecision) = (BusinessLayerConstants.AdditionalHardwareServiceCategory, null, null, null))
            }
        };

        // Maps not translated yet whose Mapster convention result differs from AutoMapper's, with the reason: the work left
        // before PR 6 switches over, which needs this list empty. A listed map that starts matching, an unlisted one that
        // starts differing, or a listed one that differs for another reason (say a DTO changed) fails
        // UntranslatedMaps_DifferOnlyWhereListed, so the list stays exact.
        private static readonly Dictionary<string, string> UntranslatedMaps = new()
        {
        };

        private static readonly Dictionary<(Type Source, Type Destination), Func<object>[]> NoSamples = new();

        private static readonly Lazy<ParityResult> Production = new(() => MappingParity.Check(
            new MapperConfiguration(cfg => cfg.AddMaps(MappingAssemblies.Names)),
            MapsterConfiguration.Create(),
            HandWrittenSamples));

        [Test]
        public void TranslatedMaps_MatchAutoMapper()
        {
            var result = Production.Value;

            TestContext.Out.WriteLine($"{result.Translated} of {result.AutoMapperMaps} AutoMapper maps are translated to Mapster; " +
                                      $"{result.Untranslated.Count} untranslated maps still differ by convention.");
            Assert.That(result.Failures, Is.Empty, string.Join(Environment.NewLine, result.Failures));
        }

        [Test]
        public void UntranslatedMaps_DifferOnlyWhereListed()
        {
            var differing = Production.Value.Untranslated;
            var newlyDiffering = differing.Where(m => !UntranslatedMaps.ContainsKey(m.Key)).Select(m => $"  {m.Key}: {m.Value}").ToList();
            var nowMatching = UntranslatedMaps.Keys.Where(m => !differing.ContainsKey(m)).Select(m => $"  {m}").ToList();
            var reasonChanged = differing.Where(m => UntranslatedMaps.TryGetValue(m.Key, out var listed) && listed != m.Value)
                .Select(m => $"  {m.Key}: was \"{UntranslatedMaps[m.Key]}\", now \"{m.Value}\"").ToList();

            var message = string.Join(Environment.NewLine, new[]
                {
                    newlyDiffering.Count > 0 ? "Differ from AutoMapper but are not in UntranslatedMaps (translate them):" : null,
                    string.Join(Environment.NewLine, newlyDiffering),
                    nowMatching.Count > 0 ? "Match AutoMapper now (remove them from UntranslatedMaps):" : null,
                    string.Join(Environment.NewLine, nowMatching),
                    reasonChanged.Count > 0 ? "Differ for another reason than listed (translate them, or update the reason):" : null,
                    string.Join(Environment.NewLine, reasonChanged)
                }.Where(line => !string.IsNullOrEmpty(line)));
            Assert.That(newlyDiffering.Count + nowMatching.Count + reasonChanged.Count, Is.Zero, message);
        }

        [Test]
        public void Configuration_Compiles()
        {
            Assert.That(() => MapsterConfiguration.Create().Compile(), Throws.Nothing);
        }

        [Test]
        public void Check_PassesAFaithfulTranslation()
        {
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Person, PersonDto>().Map(d => d.FullName, s => s.FirstName + " " + s.LastName);

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Translated, Is.EqualTo(1));
            Assert.That(result.Failures, Is.Empty);
            Assert.That(result.Untranslated.Keys, Does.Not.Contain("Person → PersonDto"));
        }

        [Test]
        public void Check_ReportsAMemberThatDiffers()
        {
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Person, PersonDto>().Map(d => d.FullName, s => s.FirstName);

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Has.One.Contains("Person → PersonDto").And.Contains("at FullName"));
        }

        [Test]
        public void Check_ListsUntranslatedMapsThatDifferByConvention()
        {
            // Nothing registered: Mapster's convention misses FullName, which AutoMapper builds with MapFrom.
            var result = MappingParity.Check(AutoMapperConfig(), MapsterSettings.Create(), NoSamples);

            Assert.That(result.Failures, Is.Empty);
            Assert.That(result.Untranslated["Person → PersonDto"], Does.Contain("at FullName"));
            Assert.That(result.Untranslated.Keys, Does.Not.Contain("Reading → ReadingDto"));
        }

        [Test]
        public void Check_ReportsAMapAutoMapperDoesNotHave()
        {
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<PersonDto, Person>();

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Has.One.Contains("AutoMapper has no map"));
            Assert.That(result.Translated, Is.Zero);
        }

        [Test]
        public void Check_CountsAMapCoveredByABaseTypeRuleAsTranslated()
        {
            // Mapster applies the Person rule to Manager too, so a wrong rule must fail Manager's map, not list it as untranslated.
            var autoMapper = new MapperConfiguration(cfg =>
            {
                cfg.CreateMap<Person, PersonDto>(MemberList.None).ForMember(d => d.FullName, o => o.MapFrom(s => s.FirstName + " " + s.LastName));
                cfg.CreateMap<Manager, PersonDto>(MemberList.None).ForMember(d => d.FullName, o => o.MapFrom(s => s.FirstName + " " + s.LastName));
            });
            var faithful = MapsterSettings.Create();
            faithful.NewConfig<Person, PersonDto>().Map(d => d.FullName, s => s.FirstName + " " + s.LastName);
            var wrong = MapsterSettings.Create();
            wrong.NewConfig<Person, PersonDto>().Map(d => d.FullName, s => s.FirstName);

            var faithfulResult = MappingParity.Check(autoMapper, faithful, NoSamples);
            var wrongResult = MappingParity.Check(autoMapper, wrong, NoSamples);

            Assert.That(faithfulResult.Translated, Is.EqualTo(2));
            Assert.That(faithfulResult.Failures, Is.Empty);
            Assert.That(wrongResult.Failures, Has.One.StartsWith("Manager → PersonDto").And.Contains("at FullName"));
            Assert.That(wrongResult.Untranslated, Is.Empty);
        }

        [Test]
        public void Check_ComparesTheEmptySample()
        {
            // Right whenever the sample has a manager, which the filled sample always does.
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Employee, EmployeeDto>().Map(d => d.HasManager, s => true);

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Has.One.Contains("on the empty sample at HasManager"));
        }

        [Test]
        public void Check_ComparesEveryHandWrittenSample()
        {
            // Right while ShowIf has an option; the second sample takes AutoMapper's fallback to ShowIfOptionId.
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Question, QuestionDto>().Map(d => d.Condition, s => s.ShowIf != null && s.ShowIf.Count > 0 ? s.ShowIf[0] : 0);
            var samples = Samples<Question, QuestionDto>(
                () => new Question { ShowIf = new List<int> { 3 } },
                () => new Question { ShowIf = new List<int>(), ShowIfOptionId = 7 });

            var result = MappingParity.Check(AutoMapperConfig(), mapster, samples);

            Assert.That(result.Failures, Has.One.Contains("on the hand-written sample 2 at Condition"));
        }

        [Test]
        public void Check_ComparesMappingOntoAnExistingDestination()
        {
            // Right on a new Room, where Id is 0 either way; on an existing one AutoMapper keeps the Id it ignores.
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<RoomUpdate, Room>().Map(d => d.Id, s => 0);

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Has.One.Contains("on the generated sample mapped onto an existing destination at Id"));
        }

        [Test]
        public void Check_SkipsMappingOntoADestinationItCannotBuild()
        {
            // Badge has no parameterless constructor, so there is no existing Badge to map onto: only new ones are compared.
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Person, Badge>().ConstructUsing(s => new Badge(s.Id));

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Is.Empty);
        }

        [Test]
        public void Check_ReportsASelfReferencingMapWithoutPreserveReference()
        {
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Node, NodeDto>();

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Has.One.Contains("PreserveReference(true)"));
        }

        [Test]
        public void Check_ReadsPreserveReferenceFromAnyRuleThatApplies()
        {
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Node, NodeDto>();
            mapster.ForDestinationType<NodeDto>().PreserveReference(true);

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Is.Empty);
        }

        [Test]
        public void Check_ComparesCyclicSamples_OnSelfReferencingMaps()
        {
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Node, NodeDto>().PreserveReference(true);

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Is.Empty);
        }

        [Test]
        public void Check_ReportsACycleTheTranslationLoses()
        {
            // Right on the plain sample, wrong on the cyclic one. The JSON leaves out AutoMapper's preserved back-reference,
            // so Mapster's explicit null in its place must count as a difference.
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Node, NodeDto>().PreserveReference(true).Map(d => d.Next, s => s.Next == s ? null : s.Next);

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Has.One.Contains("on the cyclic sample at Next"));
        }

        [Test]
        public void Check_AsksForACyclicSample_WhenTheGeneratedOneCannotCloseTheCycle()
        {
            // Ring -> Link1 -> Link2 -> Link3 -> Ring: the generated sample stops before Link3, so it holds no cycle.
            var autoMapper = new MapperConfiguration(cfg =>
            {
                cfg.CreateMap<Ring, RingDto>(MemberList.None);
                cfg.CreateMap<Link1, Link1Dto>(MemberList.None);
                cfg.CreateMap<Link2, Link2Dto>(MemberList.None);
                cfg.CreateMap<Link3, Link3Dto>(MemberList.None);
            });
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Ring, RingDto>().PreserveReference(true);
            mapster.NewConfig<Link1, Link1Dto>().PreserveReference(true);
            mapster.NewConfig<Link2, Link2Dto>().PreserveReference(true);
            mapster.NewConfig<Link3, Link3Dto>().PreserveReference(true);
            var samples = Samples<Ring, RingDto>(() =>
            {
                var ring = new Ring { Name = "r", Link = new Link1 { Link = new Link2 { Link = new Link3() } } };
                ring.Link.Link.Link.Ring = ring;
                return ring;
            });

            var withoutSample = MappingParity.Check(autoMapper, mapster, NoSamples);
            var withSample = MappingParity.Check(autoMapper, mapster, samples);

            Assert.That(withoutSample.Failures, Has.Some.StartsWith("Ring → RingDto").And.Contains("no sample has a cycle"));
            Assert.That(withSample.Failures, Has.None.StartsWith("Ring → RingDto"));
        }

        [Test]
        public void Check_ReportsAResultAutoMapperCannotSerialize()
        {
            // Text throws on both sides, so comparing what did serialize would pass without ever looking at it.
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Reading, ReadingDto>();
            var samples = Samples<Reading, ReadingDto>(() => new Reading { Value = -1 });

            var result = MappingParity.Check(AutoMapperConfig(), mapster, samples);

            Assert.That(result.Failures, Has.One.Contains("AutoMapper's result on the hand-written sample fails to serialize at Text; fix the hand-written sample"));
        }

        [Test]
        public void Check_ReportsAResultMapsterCannotSerialize()
        {
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Reading, ReadingDto>().Map(d => d.Value, s => -1);

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Has.One.Contains("Mapster's result on the generated sample fails to serialize at Text"));
        }

        [Test]
        public void Check_AsksForAHandWrittenSample_WhenNoneCanBeGenerated()
        {
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<Shape, ShapeDto>();
            var samples = Samples<Shape, ShapeDto>(() => new Circle { Name = "c" });

            var withoutSample = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);
            var withSample = MappingParity.Check(AutoMapperConfig(), mapster, samples);

            Assert.That(withoutSample.Failures, Has.One.Contains("add a hand-written one"));
            Assert.That(withSample.Failures, Is.Empty);
        }

        // A room without a floor and a user in it, each pointing at the other.
        private static (CoreWebViewModels.RoomViewModel Room, CoreWebViewModels.ApplicationUserViewModel User) RoomWithUser()
        {
            var room = Filled<CoreWebViewModels.RoomViewModel>(r => r.Floor = null);
            var user = Filled<CoreWebViewModels.ApplicationUserViewModel>(u => (u.Room, u.RoomId) = (room, room.Id));
            room.ApplicationUsers = new[] { user };
            return (room, user);
        }

        // A Language with one child Language, whose Parent points back to it.
        private static object ClassifierWithChild()
        {
            var parent = Filled<CoreEntities.Language>(l => l.Parent = null);
            var child = (CoreEntities.Language)MappingSamples.Fill(typeof(CoreEntities.Language), "child");
            (child.Parent, child.ParentId, child.Children) = (parent, parent.Id, null);
            parent.Children = new List<CoreEntities.AbstractClassifier> { child };
            return parent;
        }

        [Test]
        public void Check_RequiresTheTranslationToRefuseAnAbstractDestination()
        {
            // AutoMapper cannot create a Vehicle from any sample, so a translation that makes one up differs from it.
            var refusing = MapsterSettings.Create();
            refusing.NewConfig<VehicleForm, Vehicle>().ConstructUsing(s => AbstractDestination.Refuse<Vehicle>());
            var creating = MapsterSettings.Create();
            creating.NewConfig<VehicleForm, Vehicle>().ConstructUsing(s => new Car());

            var refusingResult = MappingParity.Check(AutoMapperConfig(), refusing, NoSamples);
            var creatingResult = MappingParity.Check(AutoMapperConfig(), creating, NoSamples);

            Assert.That(refusingResult.Failures, Is.Empty);
            Assert.That(creatingResult.Failures, Has.One.StartsWith("VehicleForm → Vehicle").And.Contains("Mapster creates one"));
        }

        [Test]
        public void Check_RequiresTheRefusalOnEverySample()
        {
            // Refuses the generated sample, which has a Name, but creates a Vehicle from the empty one and the hand-written one.
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<VehicleForm, Vehicle>().ConstructUsing(s => s.Name == null || s.Name == "hand-written" ? new Car() : AbstractDestination.Refuse<Vehicle>());
            var samples = Samples<VehicleForm, Vehicle>(() => new VehicleForm { Name = "hand-written" });

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);
            var withSample = MappingParity.Check(AutoMapperConfig(), mapster, samples);

            Assert.That(result.Failures, Has.One.StartsWith("VehicleForm → Vehicle").And.Contains("on the empty sample"));
            Assert.That(withSample.Failures, Has.One.StartsWith("VehicleForm → Vehicle").And.Contains("on the empty sample"));

            mapster = MapsterSettings.Create();
            mapster.NewConfig<VehicleForm, Vehicle>().ConstructUsing(s => s.Name == "hand-written" ? new Car() : AbstractDestination.Refuse<Vehicle>());
            Assert.That(MappingParity.Check(AutoMapperConfig(), mapster, samples).Failures, Has.One.Contains("on the hand-written sample"));
        }

        [Test]
        public void Check_ComparesMappingOntoAnExistingSubtypeOfAnAbstractDestination()
        {
            // Both refuse to create a Vehicle, so only mapping onto an existing Car shows that Name is left out.
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<VehicleForm, Vehicle>().ConstructUsing(s => AbstractDestination.Refuse<Vehicle>()).Ignore(d => d.Name);

            var result = MappingParity.Check(AutoMapperConfig(), mapster, NoSamples);

            Assert.That(result.Failures, Has.One.StartsWith("VehicleForm → Vehicle").And.Contains("mapped onto an existing Car at Name"));
        }

        [Test]
        public void Check_LeavesASubtypeWithAMapOfItsOwnToThatMap()
        {
            // Onto an existing Truck, AutoMapper uses the Truck map, which keeps Name, not the Vehicle map, which sets it.
            var autoMapper = new MapperConfiguration(cfg =>
            {
                cfg.CreateMap<VehicleForm, Vehicle>(MemberList.None);
                cfg.CreateMap<VehicleForm, Truck>(MemberList.None).ForMember(d => d.Name, o => o.Ignore());
            });
            var mapster = MapsterSettings.Create();
            mapster.NewConfig<VehicleForm, Vehicle>().ConstructUsing(s => AbstractDestination.Refuse<Vehicle>());
            mapster.NewConfig<VehicleForm, Truck>().Ignore(d => d.Name);

            var result = MappingParity.Check(autoMapper, mapster, NoSamples);

            Assert.That(result.Failures, Is.Empty);
        }

        [Test]
        public void Check_AcceptsOnlyTheRefusalAutoMapperGives()
        {
            // Mapster cannot compile an unregistered map to an abstract type, and a broken constructor throws something else:
            // neither is the refusal AutoMapper gives.
            var broken = MapsterSettings.Create();
            broken.NewConfig<VehicleForm, Vehicle>().ConstructUsing(s => BrokenVehicle());

            var unregistered = MappingParity.Check(AutoMapperConfig(), MapsterSettings.Create(), NoSamples);
            var brokenResult = MappingParity.Check(AutoMapperConfig(), broken, NoSamples);

            Assert.That(unregistered.Untranslated["VehicleForm → Vehicle"], Does.Contain("does not refuse it the way AutoMapper does"));
            Assert.That(brokenResult.Failures, Has.One.StartsWith("VehicleForm → Vehicle").And.Contains("Mapster throws InvalidOperationException"));
        }

        private static Vehicle BrokenVehicle()
        {
            throw new InvalidOperationException("Not a refusal.");
        }

        // The generated (filled) sample of T, with the members AutoMapper cannot map adjusted.
        private static T Filled<T>(Action<T> adjust)
        {
            var sample = (T)MappingSamples.Fill(typeof(T));
            adjust(sample);
            return sample;
        }

        private static Dictionary<(Type Source, Type Destination), Func<object>[]> Samples<TSource, TDestination>(params Func<object>[] samples)
        {
            return new Dictionary<(Type Source, Type Destination), Func<object>[]> { [(typeof(TSource), typeof(TDestination))] = samples };
        }

        private static MapperConfiguration AutoMapperConfig()
        {
            return new MapperConfiguration(cfg =>
            {
                cfg.CreateMap<Person, PersonDto>(MemberList.None)
                    .ForMember(d => d.FullName, o => o.MapFrom(s => s.FirstName + " " + s.LastName));
                cfg.CreateMap<Employee, EmployeeDto>(MemberList.None)
                    .ForMember(d => d.HasManager, o => o.MapFrom(s => s.Manager != null));
                cfg.CreateMap<Question, QuestionDto>(MemberList.None)
                    .ForMember(d => d.Condition, o => o.MapFrom(s => s.ShowIf != null && s.ShowIf.Count > 0 ? s.ShowIf[0] : s.ShowIfOptionId));
                cfg.CreateMap<RoomUpdate, Room>(MemberList.None)
                    .ForMember(d => d.Id, o => o.Ignore());
                cfg.CreateMap<Person, Badge>(MemberList.None);
                cfg.CreateMap<Node, NodeDto>(MemberList.None);
                cfg.CreateMap<Shape, ShapeDto>(MemberList.None);
                cfg.CreateMap<Reading, ReadingDto>(MemberList.None);
                cfg.CreateMap<VehicleForm, Vehicle>(MemberList.None);
            });
        }

        public class Person
        {
            public int Id { get; set; }

            public string FirstName { get; set; }

            public string LastName { get; set; }
        }

        public class PersonDto
        {
            public int Id { get; set; }

            public string FullName { get; set; }
        }

        public class Manager : Person
        {
        }

        public class Badge
        {
            public Badge(int id)
            {
                Id = id;
            }

            public int Id { get; }
        }

        public class Employee
        {
            public Person Manager { get; set; }
        }

        public class EmployeeDto
        {
            public bool HasManager { get; set; }
        }

        public class Question
        {
            public List<int> ShowIf { get; set; }

            public int ShowIfOptionId { get; set; }
        }

        public class QuestionDto
        {
            public int Condition { get; set; }
        }

        public class RoomUpdate
        {
            public int Id { get; set; }

            public string Name { get; set; }
        }

        public class Room
        {
            public int Id { get; set; }

            public string Name { get; set; }
        }

        public class Node
        {
            public string Name { get; set; }

            public Node Next { get; set; }
        }

        public class NodeDto
        {
            public string Name { get; set; }

            public NodeDto Next { get; set; }
        }

        public class Ring
        {
            public string Name { get; set; }

            public Link1 Link { get; set; }
        }

        public class Link1
        {
            public Link2 Link { get; set; }
        }

        public class Link2
        {
            public Link3 Link { get; set; }
        }

        public class Link3
        {
            public Ring Ring { get; set; }
        }

        public class RingDto
        {
            public string Name { get; set; }

            public Link1Dto Link { get; set; }
        }

        public class Link1Dto
        {
            public Link2Dto Link { get; set; }
        }

        public class Link2Dto
        {
            public Link3Dto Link { get; set; }
        }

        public class Link3Dto
        {
            public RingDto Ring { get; set; }
        }

        public class Reading
        {
            public int Value { get; set; }
        }

        public class ReadingDto
        {
            public int Value { get; set; }

            public string Text => Value < 0 ? throw new InvalidOperationException("No reading.") : Value.ToString();
        }

        public abstract class Shape
        {
            public string Name { get; set; }
        }

        public class Circle : Shape
        {
        }

        public class ShapeDto
        {
            public string Name { get; set; }
        }

        public class VehicleForm
        {
            public string Name { get; set; }
        }

        public abstract class Vehicle
        {
            public string Name { get; set; }
        }

        public class Car : Vehicle
        {
        }

        public class Truck : Vehicle
        {
        }
    }
}
