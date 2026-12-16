using System;
using System.Collections.Generic;
using System.Linq;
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
using Shrooms.Premium.Presentation.WebViewModels.Wall.Posts;
using CoreEntities = Shrooms.DataLayer.EntityModels.Models;
using CoreWebViewModels = Shrooms.Presentation.WebViewModels.Models;

namespace Shrooms.Premium.Tests.ModelMappings
{
    /// <summary>
    /// Samples on top of the generated ones, which the mapping snapshots map too: for a source that cannot be generated
    /// (abstract types), for values a map needs in a certain shape (strings it parses as JSON or time zone ids), for the
    /// branches of conditional maps, and for self-referencing maps whose cycle the generated sample cannot close. Several
    /// leave out a member AutoMapper had no map for, so that the parity gate could compare the rest with AutoMapper.
    /// </summary>
    public static class HandWrittenSamples
    {
        public static readonly IReadOnlyDictionary<(Type Source, Type Destination), Func<object>[]> All = new Dictionary<(Type Source, Type Destination), Func<object>[]>
        {
            // A comment without likes (AutoMapper had no LikeViewModel -> LikesCollection map).
            [(typeof(CoreWebViewModels.CommentViewModel), typeof(Comment))] = new Func<object>[]
            {
                () => Filled<CoreWebViewModels.CommentViewModel>(c => c.Likes = null)
            },
            // A committee without people (AutoMapper had no ApplicationUserMinimalViewModel -> ApplicationUser map).
            [(typeof(CommitteeViewModel), typeof(Committee))] = new Func<object>[]
            {
                () => Filled<CommitteeViewModel>(c => (c.Members, c.Leads, c.Delegates) = (null, null, null))
            },
            [(typeof(CommitteePostViewModel), typeof(Committee))] = new Func<object>[]
            {
                () => Filled<CommitteePostViewModel>(c => (c.Members, c.Leads, c.Delegates) = (null, null, null))
            },
            // A post without likes (AutoMapper had no LikeDto -> UserViewModel map).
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
            // AbstractViewModel.Id is an int, parsed from the user's string Id.
            [(typeof(CoreEntities.ApplicationUser), typeof(AbstractViewModel))] = new Func<object>[]
            {
                () => Filled<CoreEntities.ApplicationUser>(u => u.Id = "42")
            },
            // Sources without a member AutoMapper had no map for.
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
            }
        };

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

        // The generated (filled) sample of T, adjusted.
        private static T Filled<T>(Action<T> adjust)
        {
            var sample = (T)MappingSamples.Fill(typeof(T));
            adjust(sample);
            return sample;
        }
    }
}
