using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Identity;

namespace Wallow.Inquiries.Api.Controllers;

/// <summary>Every page is authorized separately. A cursor only carries a position in that caller's list.</summary>
internal sealed class InquiryCursor(
    IDataProtectionProvider provider, string audience, Guid tenant, string? user, string? client, InquiryStatus? status)
{
    private readonly ITimeLimitedDataProtector _protector = provider.CreateProtector(
        "Wallow.Inquiries.Cursor.v1", audience, tenant.ToString("D"), $"user={user}", $"client={client}", $"status={status}")
        .ToTimeLimitedDataProtector();

    internal bool TryRead(string? cursor, out InquiryPosition? position)
    {
        position = null;
        if (cursor is null)
        {
            return true;
        }

        if (cursor.Length is 0 or > 1024)
        {
            return false;
        }

        try
        {
            byte[] token = WebEncoders.Base64UrlDecode(cursor);
            if (!string.Equals(cursor, WebEncoders.Base64UrlEncode(token), StringComparison.Ordinal))
            {
                return false;
            }

            byte[] data = _protector.Unprotect(token, out _);
            position = JsonSerializer.Deserialize<InquiryPosition>(data);
            return position is not null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
        {
            return false;
        }
    }

    internal InquirySummaryPage ToPage(InquiryWindow window)
    {
        if (!window.HasMore)
        {
            return new InquirySummaryPage(window.Items, null);
        }

        InquirySummary last = window.Items[^1];
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(new InquiryPosition(last.CreatedAt, InquiryId.Create(last.Id)));
        byte[] token = _protector.Protect(data, TimeSpan.FromMinutes(15));
        return new InquirySummaryPage(window.Items, WebEncoders.Base64UrlEncode(token));
    }
}
