using System;
using NUnit.Framework;
using Shrooms.Domain.Services.PersonalAccessTokens;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class PersonalAccessTokenFormatTests
    {
        private static readonly string Secret = new string('a', 64);

        [TestCase("visma")]
        [TestCase("my_org")]
        [TestCase("org-2")]
        public void Create_Round_Trips_The_Tenant(string tenant)
        {
            var token = PersonalAccessTokenFormat.Create(tenant);

            Assert.That(PersonalAccessTokenFormat.TryGetTenant(token, out var parsed), Is.True);
            Assert.That(parsed, Is.EqualTo(tenant));
        }

        [Test]
        public void Create_Makes_A_Different_Secret_Each_Time()
        {
            Assert.That(PersonalAccessTokenFormat.Create("visma"), Is.Not.EqualTo(PersonalAccessTokenFormat.Create("visma")));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("has space")]
        public void Create_Refuses_A_Tenant_That_Could_Not_Be_Read_Back(string tenant)
        {
            Assert.Throws<ArgumentException>(() => PersonalAccessTokenFormat.Create(tenant));
        }

        [Test]
        public void TryGetTenant_Reads_The_Part_Before_The_Last_Underscore()
        {
            Assert.That(PersonalAccessTokenFormat.TryGetTenant("smn_pat_my_org_" + Secret, out var tenant), Is.True);
            Assert.That(tenant, Is.EqualTo("my_org"));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("smn_pat_")]
        [TestCase("smn_pat__aaaa")]
        [TestCase("Bearer smn_pat_visma_aaaa")]
        [TestCase("smn_pat_visma_short")]
        [TestCase("SMN_PAT_visma_")]
        public void TryGetTenant_Refuses_Malformed_Values(string value)
        {
            Assert.That(PersonalAccessTokenFormat.TryGetTenant(value, out var tenant), Is.False);
            Assert.That(tenant, Is.Null);
        }

        [Test]
        public void TryGetTenant_Refuses_A_Missing_Tenant()
        {
            Assert.That(PersonalAccessTokenFormat.TryGetTenant("smn_pat__" + Secret, out _), Is.False);
        }

        [Test]
        public void TryGetTenant_Refuses_Uppercase_Hex()
        {
            Assert.That(PersonalAccessTokenFormat.TryGetTenant("smn_pat_visma_" + new string('A', 64), out _), Is.False);
        }

        [Test]
        public void Hash_Is_Lowercase_Sha256_Hex()
        {
            var hash = PersonalAccessTokenFormat.Hash("smn_pat_visma_" + Secret);

            Assert.That(hash, Has.Length.EqualTo(64));
            Assert.That(hash, Does.Match("^[0-9a-f]{64}$"));
            Assert.That(PersonalAccessTokenFormat.Hash("smn_pat_visma_" + Secret), Is.EqualTo(hash));
        }
    }
}
