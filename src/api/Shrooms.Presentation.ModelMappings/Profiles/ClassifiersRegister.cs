using Mapster;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Presentation.ModelMappings.MapsterSetup;
using Shrooms.Presentation.WebViewModels.Models;
using Shrooms.Presentation.WebViewModels.Models.PostModels;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the classifier maps of the <see cref="Other"/> AutoMapper profile.</summary>
    public class ClassifiersRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            // AbstractClassifier is abstract, so neither library can create one. These maps only run nested, on the Parent of
            // a classifier view model (CertificateViewModel -> Certificate), where a null Parent maps to null.
            config.NewConfig<AbstractClassifierViewModel, AbstractClassifier>()
                .PreserveReference(true)
                .ConstructUsing(src => AbstractDestination.Refuse<AbstractClassifier>())
                .Ignore(dest => dest.OrganizationId);
            config.NewConfig<AbstractClassifierPostViewModel, AbstractClassifier>()
                .ConstructUsing(src => AbstractDestination.Refuse<AbstractClassifier>())
                .Ignore(dest => dest.OrganizationId);

            config.NewConfig<AbstractClassifier, AbstractClassifierPostViewModel>();
            config.NewConfig<AbstractClassifier, AbstractClassifierViewModel>()
                .PreserveReference(true)
                .Map(dest => dest.AbstractClassifierType, src => src.GetType().Name);

            config.NewConfig<AbstractClassifierAbstractViewModel, Language>()
                .Ignore(dest => dest.Organization, dest => dest.Parent, dest => dest.Children);
        }
    }
}
