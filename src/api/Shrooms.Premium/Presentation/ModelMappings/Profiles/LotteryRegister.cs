using Mapster;
using Shrooms.Premium.DataTransferObjects.Models.Lotteries;
using Shrooms.Premium.Presentation.WebViewModels.Lotteries;

namespace Shrooms.Premium.Presentation.ModelMappings.Profiles
{
    /// <summary>Mapster translation of the <see cref="LotteryProfile"/> AutoMapper profile.</summary>
    public class LotteryRegister : IRegister
    {
        public void Register(TypeAdapterConfig config)
        {
            CreateViewModelToDtoMappings(config);
            CreateDtoToViewModelMappings(config);
        }

        private static void CreateViewModelToDtoMappings(TypeAdapterConfig config)
        {
            config.NewConfig<LotteryTicketReceiverViewModel, LotteryTicketReceiverDto>();
            config.NewConfig<LotteryListingArgsViewModel, LotteryListingArgsDto>();
            config.NewConfig<CreateLotteryViewModel, LotteryDto>()
                .Ignore(dest => dest.Id);
            config.NewConfig<LotteryDetailsViewModel, LotteryDetailsDto>()
                .Ignore(dest => dest.Buyer);
            config.NewConfig<EditDraftedLotteryViewModel, LotteryDto>();
            config.NewConfig<EditStartedLotteryViewModel, EditStartedLotteryDto>();
            config.NewConfig<BuyLotteryTicketsViewModel, BuyLotteryTicketsDto>();
            config.NewConfig<LotteryDetailsBuyerViewModel, LotteryDetailsBuyerDto>();
            config.NewConfig<LotteryParticipantViewModel, LotteryParticipantDto>();
            config.NewConfig<LotteryWidgetViewModel, LotteryDetailsDto>()
                .Ignore(
                    dest => dest.Description,
                    dest => dest.Status,
                    dest => dest.Images,
                    dest => dest.Participants,
                    dest => dest.RefundFailed,
                    dest => dest.GiftedTicketLimit,
                    dest => dest.Buyer);
        }

        private static void CreateDtoToViewModelMappings(TypeAdapterConfig config)
        {
            config.NewConfig<LotteryTicketReceiverDto, LotteryTicketReceiverViewModel>();
            config.NewConfig<LotteryDto, CreateLotteryViewModel>();
            config.NewConfig<LotteryDetailsDto, LotteryDetailsViewModel>();
            config.NewConfig<LotteryDto, EditDraftedLotteryViewModel>();
            config.NewConfig<BuyLotteryTicketsDto, BuyLotteryTicketsViewModel>();
            config.NewConfig<EditStartedLotteryDto, EditStartedLotteryViewModel>();
            config.NewConfig<LotteryParticipantDto, LotteryParticipantViewModel>();
            config.NewConfig<LotteryDetailsDto, LotteryWidgetViewModel>();
            config.NewConfig<LotteryDetailsBuyerDto, LotteryDetailsBuyerViewModel>();
            config.NewConfig<LotteryDto, LotteryViewModel>();
        }
    }
}
