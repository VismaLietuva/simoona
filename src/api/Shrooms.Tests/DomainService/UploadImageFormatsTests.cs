using NUnit.Framework;
using Shrooms.Domain.ServiceValidators.Validators.Images;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Memory;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    [NonParallelizable]
    public class UploadImageFormatsTests
    {
        [Test]
        public void Configuration_UsesTheMemoryLimitSetAtStartup()
        {
            var original = Configuration.Default.MemoryAllocator;
            var limited = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 256 });
            try
            {
                Configuration.Default.MemoryAllocator = limited;

                Assert.That(UploadImageFormats.Configuration.MemoryAllocator, Is.SameAs(limited));
            }
            finally
            {
                Configuration.Default.MemoryAllocator = original;
            }
        }
    }
}
