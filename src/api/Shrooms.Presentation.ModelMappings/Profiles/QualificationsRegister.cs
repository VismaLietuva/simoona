using Mapster;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Presentation.WebViewModels.Models;
using Shrooms.Presentation.WebViewModels.Models.Certificate;
using Shrooms.Presentation.WebViewModels.Models.Exam;
using Shrooms.Presentation.WebViewModels.Models.PostModels;
using Shrooms.Presentation.WebViewModels.Models.Skill;

namespace Shrooms.Presentation.ModelMappings.Profiles
{
    /// <summary>
    /// Mapster translation of the qualification level, certificate, exam and skill maps of the <see cref="Other"/> AutoMapper profile.
    /// </summary>
    public class QualificationsRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateQualificationLevelMappings(config);
            CreateCertificateMappings(config);
            CreateExamMappings(config);
            CreateSkillMappings(config);
        }

        private static void CreateQualificationLevelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<QualificationLevelViewModel, QualificationLevel>()
                .Ignore(dest => dest.ApplicationUsers);
            config.NewConfig<QualificationLevel, QualificationLevelViewModel>();
            config.NewConfig<QualificationLevel, QualificationLevelMiniViewModel>();
            config.NewConfig<QualificationLevel, QualificationLevelAutoCompleteViewModel>();
            config.NewConfig<QualificationLevelPostViewModel, QualificationLevel>()
                .Ignore(dest => dest.Id);
        }

        private static void CreateCertificateMappings(TypeAdapterConfig config)
        {
            config.NewConfig<CertificateViewModel, Certificate>()
                .Ignore(dest => dest.OrganizationId);
            config.NewConfig<Certificate, CertificateViewModel>();
            config.NewConfig<CertificatePostViewModel, Certificate>()
                .Ignore(dest => dest.Exams);
            config.NewConfig<CertificatePostViewModel, int>().MapWith(src => src.Id);
            config.NewConfig<Certificate, CertificatePostViewModel>();
            config.NewConfig<Certificate, CertificateAutoCompleteViewModel>();
            config.NewConfig<Certificate, CertificateMiniViewModel>();
        }

        private static void CreateExamMappings(TypeAdapterConfig config)
        {
            config.NewConfig<Exam, ExamViewModel>();
            config.NewConfig<Exam, int>().MapWith(src => src.Id);
            config.NewConfig<Exam, ExamAutoCompleteViewModel>();
            config.NewConfig<Exam, ExamMiniViewModel>();
            config.NewConfig<ExamPostViewModel, Exam>()
                .Ignore(dest => dest.Id);
            config.NewConfig<ExamPostViewModel, int>().MapWith(src => src.Id);
        }

        private static void CreateSkillMappings(TypeAdapterConfig config)
        {
            config.NewConfig<Skill, SkillMiniViewModel>();
            config.NewConfig<Skill, SkillAutoCompleteViewModel>();
            config.NewConfig<SkillPostViewModel, Skill>()
                .Ignore(dest => dest.Id);

            // Used by unit tests only.
            config.NewConfig<SkillMiniViewModel, Skill>();
        }
    }
}
