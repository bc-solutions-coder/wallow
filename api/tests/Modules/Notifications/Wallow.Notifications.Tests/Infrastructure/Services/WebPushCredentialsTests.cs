using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public sealed class WebPushCredentialsTests
{
    [Fact]
    public void RetirementPreservesOtherSubscriptionsAndStopsNewRegistrationsOnOldVersions()
    {
        WebPushSigningKey old = new("old", "first", "private", false);
        WebPushSigningKey current = new("current", "second", "private", false);
        WebPushCredentials active = new("mailto:push@example.com", current.Id, [old, current]);

        active.CanRegister(old.Id, existingSubscription: true).Should().BeTrue();
        active.CanRegister(old.Id, existingSubscription: false).Should().BeFalse();
        active.CanRegister(current.Id, existingSubscription: false).Should().BeTrue();
        active.Retire("unknown").Should().BeNull();

        WebPushCredentials retired = active.Retire(old.Id)!;
        retired.Keys.Single(key => key.Id == old.Id).PrivateKey.Should().BeNull();
        retired.CanRegister(old.Id, existingSubscription: true).Should().BeFalse();
        retired.IsAvailable(current.Id).Should().BeTrue();
        retired.Retire(old.Id).Should().BeEquivalentTo(retired);
        retired.Retire(current.Id)!.CurrentKeyId.Should().BeNull();
        active.IsAvailable(old.Id).Should().BeTrue();
    }

    [Fact]
    public void RotationRetainsOldSigningKeyAndRetirementCannotBeReversed()
    {
        using ECDsa signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters parameters = signingKey.ExportParameters(true);
        string publicKey = Base64Url.EncodeToString([4, .. parameters.Q.X!, .. parameters.Q.Y!]);
        string privateKey = Base64Url.EncodeToString(parameters.D!);
        WebPushSigningKey oldKey = new("old", publicKey, privateKey, false);
        WebPushCredentials initial = new("mailto:push@example.com", "old", [oldKey]);
        initial.IsValidReplacementFor(null).Should().BeTrue();
        WebPushCredentials retired = initial with { CurrentKeyId = null, Keys = [oldKey with { Retired = true, PrivateKey = null }] };
        retired.IsValidReplacementFor(initial).Should().BeTrue();
        initial.IsValidReplacementFor(retired).Should().BeFalse();
        JsonSerializer.Deserialize<WebPushCredentials>(JsonSerializer.Serialize(initial)).Should().NotBeNull();
    }

    [Fact]
    public void MissingOrMismatchedPrivateKeyCannotSignForAnExistingPublicKey()
    {
        using ECDsa first = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using ECDsa other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters parameters = first.ExportParameters(true);
        WebPushSigningKey key = new("key", Base64Url.EncodeToString([4, .. parameters.Q.X!, .. parameters.Q.Y!]),
            Base64Url.EncodeToString(parameters.D!), false);
        WebPushCredentials current = new("mailto:push@example.com", key.Id, [key]);
        current.IsValidReplacementFor(null).Should().BeTrue();
        key.ToString().Should().NotContain(key.PrivateKey!);
        (current with { Keys = [key with { PrivateKey = null }] }).IsValidReplacementFor(current).Should().BeFalse();
        (current with { Keys = [key with { PrivateKey = Base64Url.EncodeToString(other.ExportParameters(true).D!) }] })
            .IsValidReplacementFor(current).Should().BeFalse();
        (current with { Subject = "https://user:secret@example.com" }).IsValidReplacementFor(current).Should().BeFalse();
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    public async Task UnreadableHistoryCannotBeOverwrittenByRotationOrReplacement(string invalid)
    {
        ITenantPushConfigurationRepository repository = Substitute.For<ITenantPushConfigurationRepository>();
        IPushCredentialEncryptor encryptor = Substitute.For<IPushCredentialEncryptor>();
        TenantPushConfiguration existing = TenantPushConfiguration.Create(TenantId.New(), PushPlatform.WebPush, "ciphertext", TimeProvider.System);
        repository.GetByPlatformAsync(PushPlatform.WebPush, Arg.Any<CancellationToken>()).Returns(existing);
        encryptor.Decrypt("ciphertext").Returns(invalid);
        WebPushConfiguration configuration = new(repository, encryptor, TimeProvider.System, Substitute.For<ITenantContext>());
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        using ECDsa signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters parameters = signer.ExportParameters(true);
        WebPushSigningKey key = new("new", Base64Url.EncodeToString([4, .. parameters.Q.X!, .. parameters.Q.Y!]),
            Base64Url.EncodeToString(parameters.D!), false);
        string replacement = JsonSerializer.Serialize(new WebPushCredentials("mailto:push@example.com", key.Id, [key]));

        (await configuration.ValidateReplacementAsync(replacement, null, cancellation)).Should().BeTrue();
        (await configuration.ValidateReplacementAsync(replacement, existing.EncryptedCredentials, cancellation)).Should().BeFalse();
        (await configuration.RotateAsync("mailto:push@example.com", cancellation)).Should().BeNull();
        await repository.DidNotReceive().UpsertAsync(Arg.Any<TenantPushConfiguration>(), Arg.Any<CancellationToken>());
    }
}
