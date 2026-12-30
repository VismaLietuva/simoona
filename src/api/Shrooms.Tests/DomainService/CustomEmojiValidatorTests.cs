using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models.Emoji;
using Shrooms.Domain.ServiceValidators.Validators.Emoji;
using Shrooms.Tests.Extensions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class CustomEmojiValidatorTests
    {
        private DbSet<CustomEmoji> _customEmojisDbSet;
        private ICustomEmojiValidator _validator;

        [SetUp]
        public void TestInitializer()
        {
            var uow = Substitute.For<IUnitOfWork2>();

            _customEmojisDbSet = uow.MockDbSetForAsync<CustomEmoji>();

            _validator = new CustomEmojiValidator(uow);
        }

        private static MemoryStream CreatePngStream(int width, int height)
        {
            using var image = new Image<Rgba32>(width, height);
            var stream = new MemoryStream();
            image.SaveAsPng(stream);
            stream.Position = 0;
            return stream;
        }

        // The start of a TIFF file. The TIFF reader would report a damaged image; without it the format is unknown.
        private static MemoryStream BigTiffHeader()
        {
            var bytes = new byte[24];
            bytes[0] = (byte)'I';
            bytes[1] = (byte)'I';
            bytes[2] = 43;
            bytes[4] = 8;
            bytes[8] = 16;
            bytes[16] = 100;
            return new MemoryStream(bytes);
        }

        [Test]
        public async Task Should_Not_Run_The_Tiff_Decoder_On_An_Image()
        {
            using var stream = BigTiffHeader();

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _validator.CheckImageAsync(stream));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.InvalidCustomEmojiImage));
            Assert.That(ex.ErrorMessage, Is.EqualTo("File is not a recognized image format"));
        }

        [TestCase("party-parrot")]
        [TestCase("smile_2")]
        [TestCase("a")]
        [TestCase("+1-parrot")]
        public void Should_Not_Throw_For_Valid_Name(string name)
        {
            Assert.DoesNotThrow(() => _validator.CheckNameFormat(name));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("UPPER")]
        [TestCase("has space")]
        [TestCase(":smile:")]
        [TestCase("ąžuolas")]
        [TestCase("123456789012345678901234567890123456789012345678901")]
        public void Should_Throw_If_Name_Format_Is_Invalid(string name)
        {
            var ex = Assert.Throws<ValidationException>(() => _validator.CheckNameFormat(name));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.InvalidCustomEmojiName));
        }

        [TestCase("+1")]
        [TestCase("-1")]
        [TestCase("smile")]
        [TestCase("skin-tone-2")]
        [TestCase("skin-tone-6")]
        public void Should_Throw_If_Name_Is_A_Standard_Emoji(string name)
        {
            var ex = Assert.Throws<ValidationException>(() => _validator.CheckNameIsNotStandardEmoji(name));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.DuplicatesIntolerable));
        }

        [TestCase("+1-parrot")]
        [TestCase("party-parrot")]
        [TestCase("skin-tone-1")]
        [TestCase("skin-tone-7")]
        public void Should_Not_Throw_If_Name_Is_Not_A_Standard_Emoji(string name)
        {
            Assert.DoesNotThrow(() => _validator.CheckNameIsNotStandardEmoji(name));
        }

        [Test]
        public async Task Should_Throw_If_Name_Is_Taken()
        {
            var emojis = new List<CustomEmoji>
            {
                new()
                    { Id = 1, Name = "party-parrot", OrganizationId = 2 }
            };
            _customEmojisDbSet.SetDbSetDataForAsync(emojis.AsQueryable());

            var ex = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _validator.CheckIfNameIsTakenAsync("party-parrot", 2));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.DuplicatesIntolerable));
        }

        [Test]
        public async Task Should_Not_Throw_If_Name_Is_Taken_In_Other_Organization()
        {
            var emojis = new List<CustomEmoji>
            {
                new()
                    { Id = 1, Name = "party-parrot", OrganizationId = 3 }
            };
            _customEmojisDbSet.SetDbSetDataForAsync(emojis.AsQueryable());

            await Assert.DoesNotThrowAsync(async () => await _validator.CheckIfNameIsTakenAsync("party-parrot", 2));
        }

        [Test]
        public async Task Should_Not_Throw_For_Valid_Image()
        {
            using var stream = CreatePngStream(128, 128);

            await Assert.DoesNotThrowAsync(async () => await _validator.CheckImageAsync(stream));
            Assert.That(stream.Position, Is.EqualTo(0));
        }

        [Test]
        public async Task Should_Throw_If_File_Is_Not_A_Valid_Image()
        {
            using var stream = new MemoryStream(new byte[] { 1, 2, 3, 4 });

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _validator.CheckImageAsync(stream));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.InvalidCustomEmojiImage));
        }

        [Test]
        public async Task Should_Throw_If_Image_Dimensions_Are_Too_Large()
        {
            using var stream = CreatePngStream(600, 600);

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _validator.CheckImageAsync(stream));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.CustomEmojiImageTooLarge));
        }
    }
}
