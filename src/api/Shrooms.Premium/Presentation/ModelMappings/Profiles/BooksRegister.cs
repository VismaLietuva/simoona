using System.Collections.Generic;
using Mapster;
using Shrooms.Premium.DataTransferObjects.Models.Books;
using Shrooms.Premium.DataTransferObjects.Models.Books.BookDetails;
using Shrooms.Premium.DataTransferObjects.Models.Books.BooksByOffice;
using Shrooms.Premium.DataTransferObjects.Models.LazyPaged;
using Shrooms.Premium.Presentation.WebViewModels.Book;
using Shrooms.Premium.Presentation.WebViewModels.Book.BookDetails;
using Shrooms.Premium.Presentation.WebViewModels.Book.BooksByOffice;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="Books"/> AutoMapper profile.</summary>
    public class BooksRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateDtoToViewModelMappings(config);
            CreateViewModelToDtoMappings(config);
        }

        private static void CreateDtoToViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<RetrievedBookInfoDto, RetrievedBookForPostViewModel>();

            config.NewConfig<RetrievedBookInfoDto, RetrievedBookInfoViewModel>();
            config.NewConfig<BooksByOfficeDto, BooksByOfficeViewModel>();
            config.NewConfig<BasicBookUserDto, BasicBookUserViewModel>();
            // LazyPaged has no parameterless constructor. As with AutoMapper's ConstructUsing, the members are then mapped
            // from the source by name, Entries through the BooksByOfficeDto map above, so they overwrite what the
            // constructor set (PageCount included).
            config.NewConfig<ILazyPaged<BooksByOfficeDto>, LazyPaged<BooksByOfficeViewModel>>()
                .ConstructUsing(src => new LazyPaged<BooksByOfficeViewModel>(new List<BooksByOfficeViewModel>(), src.Page, src.PageSize, src.ItemCount));
            config.NewConfig<BookDetailsDto, BookDetailsViewModel>();
            config.NewConfig<BookDetailsLogDto, BookDetailsLogViewModel>();
            config.NewConfig<BookDetailsAdministrationDto, BookDetailsAdministrationViewModel>();
            config.NewConfig<BookQuantityByOfficeDto, BookQuantityByOfficeViewModel>();
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<NewBookViewModel, NewBookDto>();
            config.NewConfig<NewBookQuantityViewModel, NewBookQuantityDto>();
            config.NewConfig<EditBookViewModel, EditBookDto>();
        }
    }
}
