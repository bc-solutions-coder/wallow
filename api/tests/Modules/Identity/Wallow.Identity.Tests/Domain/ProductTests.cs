using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Tests.Domain;

public sealed class ProductTests
{
    [Fact]
    public void Grant_requires_live_membership_of_the_owning_tenant()
    {
        Tenant tenant = Tenant.Create("North", "north", Guid.NewGuid(), TimeProvider.System);
        Product product = Product.Create(tenant.Id, "Orders", "Orders");
        product.Id.Value.Should().NotBe(tenant.Id.Value);
        product.Slug.Should().Be("orders");

        Guid userId = Guid.NewGuid();
        Membership foreign = Membership.Enroll(userId, TenantId.New(), Guid.NewGuid(), TimeProvider.System);
        Membership pending = Membership.RequestAccess(userId, tenant.Id, TimeProvider.System);
        Membership member = Membership.Enroll(userId, tenant.Id, Guid.NewGuid(), TimeProvider.System);

        Action grantForeign = () => Grant(foreign);
        Action grantPending = () => Grant(pending);
        grantForeign.Should().Throw<InvalidOperationException>();
        grantPending.Should().Throw<InvalidOperationException>();

        ProductAdmission grant = Grant(member);
        grant.TenantId.Should().Be(tenant.Id);
        grant.ProductId.Should().Be(product.Id);
        grant.UserId.Should().Be(userId);
        grant.Role.Should().Be("customer");

        ProductAdmission Grant(Membership membership) =>
            ProductAdmission.Grant(product, membership, "customer", Guid.NewGuid(), TimeProvider.System);
    }

    [Fact]
    public void Registration_requires_a_distinct_product()
    {
        TenantId owner = TenantId.New();
        Action missing = () => Register(default);
        Action sameId = () => Register(ProductId.Create(owner.Value));
        missing.Should().Throw<BusinessRuleException>();
        sameId.Should().Throw<BusinessRuleException>();
        RegisteredClient client = Register(ProductId.New());
        client.TenantId.Should().Be(owner);
        client.ProductId.Value.Should().NotBe(owner.Value);

        RegisteredClient Register(ProductId id) => RegisteredClient.Create("orders", owner, id, "Orders",
            RegisteredClientKind.Application, Guid.NewGuid(), TimeProvider.System);
    }
}
