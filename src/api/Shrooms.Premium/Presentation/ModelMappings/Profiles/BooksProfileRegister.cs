using Mapster;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Books;
using Shrooms.Premium.DataTransferObjects.Models.Books;
using Shrooms.Premium.Presentation.WebViewModels.Book;
using Shrooms.Premium.Presentation.WebViewModels.Book.BookDetails;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="BooksProfile"/> AutoMapper profile (the mobile book maps).</summary>
    public class BooksProfileRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateModelMappings(config);
            CreateDtoToViewModelMappings(config);
            CreateViewModelToDtoMappings(config);
        }

        private static void CreateModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<BookMobileDto, Book>();
            config.NewConfig<Book, BookMobileDto>();
            config.NewConfig<ApplicationUser, MobileUserDto>();
        }

        private static void CreateDtoToViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<BookMobileGetDto, BookMobileGetViewModel>();
            config.NewConfig<OfficeBookDto, OfficeBookViewModel>();
            config.NewConfig<MobileUserDto, MobileUserViewModel>();
            config.NewConfig<BookMobileLogDto, BookMobileLogViewModel>();
            config.NewConfig<RetrievedBookInfoDto, RetrievedMobileBookInfoViewModel>();
            config.NewConfig<BookReportDto, BookReportViewModel>();
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<BookMobilePostViewModel, BookMobilePostDto>();
            config.NewConfig<BookMobileReturnViewModel, BookMobileReturnDto>();
            config.NewConfig<BookMobileTakeViewModel, BookTakeDto>();
            config.NewConfig<BookMobileTakeSpecificViewModel, BookMobileTakeSpecificDto>();
            config.NewConfig<BookMobileGetViewModel, BookMobileGetDto>();
            config.NewConfig<BookReportViewModel, BookReportDto>();
        }
    }
}
