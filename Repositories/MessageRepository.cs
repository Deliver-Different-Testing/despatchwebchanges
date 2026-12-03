using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Extensions;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.MessageModels;
using DespatchWeb.Models.RequestModels;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Serilog;

namespace DespatchWeb.Repositories;

public class MessageRepository(
    IDbContextFactory<DespatchContext> contextFactory,
    ITenantInfoService infoService,
    ITenantClock clock,
    IMessageHelperService messageHelper,
    IMemoryCache cache) : BaseRepository(contextFactory), IMessageRepository
{
    private const int RecentMessageDays = 90;

    public async Task<int> GetUnreadMessageCountAsync()
    {
        var currentStaffId = infoService.GetStaffId();
        var cacheKey = $"unread-messages:{infoService.GetCurrentTenantId()}:{currentStaffId}";

        // Try cache first
        if (cache.TryGetValue<int>(cacheKey, out var cachedCount))
        {
            return cachedCount;
        }

        var unreadCount = await Context.GetUnreadMessageCountAsync(currentStaffId, null);

        // Cache with sliding expiration matching poll interval
        cache.Set(
            cacheKey,
            unreadCount,
            new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60),
                Priority = CacheItemPriority.Normal
            });

        return unreadCount;
    }

    public async Task<IReadOnlyList<RecentMessageViewModel>> GetRecentListAsync(bool archived = false)
    {
        var staffId = infoService.GetStaffId();
        var partnerMessages = PartnerMessages(
            Context.TucManualMessages, staffId, clock.TenantNow.AddDays(-RecentMessageDays));

        var stats = await ConversationStats(partnerMessages);
        // Only partners inside the 90-day window can be listed, so archive rows for older conversations are never read.
        var (statCourierIds, statStaffIds) = SplitByType(stats.Keys
            .Select(k => new ConversationKey(k.OtherPartyId,
                k.IsCourier ? OtherMessagePartyType.Courier : OtherMessagePartyType.Staff))
            .ToList());
        var watermarks = await ArchiveRowsFor(staffId, statCourierIds, statStaffIds)
            .ToDictionaryAsync(a => (a.OtherPartyId, IsCourier: a.OtherPartyType == (byte)OtherMessagePartyType.Courier),
                a => a.ArchivedThroughMessageId);

        // Stats and the latest-message query run separately, so a message landing between them is missing from the
        // stats; checking the latest message's own id too keeps it out of the archived view.
        bool IsArchived(PartnerMessage m) =>
            watermarks.TryGetValue((m.OtherPartyId, m.IsCourier), out var through)
            && stats.TryGetValue((m.OtherPartyId, m.IsCourier), out var stat)
            && stat.MaxMessageId <= through
            && m.UcmmId <= through;

        var latest = (await LatestMessagePerPartner(partnerMessages).ToListAsync())
            .Where(m => IsArchived(m) == archived)
            .ToList();

        var courierIds = latest.Where(m => m.IsCourier).Select(m => m.OtherPartyId).ToList();
        var staffIds = latest.Where(m => !m.IsCourier).Select(m => m.OtherPartyId).ToList();

        var couriers = await Context.TucCouriers
            .Include(c => c.CourierLogInOut)
            .Where(c => courierIds.Contains(c.UccrId))
            .ToDictionaryAsync(c => c.UccrId);
        var staff = await Context.TucStaffs
            .Where(s => staffIds.Contains(s.UcstId))
            .ToDictionaryAsync(s => s.UcstId);

        return latest
            .Select(m =>
            {
                var otherParty = m.IsCourier
                    ? messageHelper.DescribeCourier(m.OtherPartyId, couriers.GetValueOrDefault(m.OtherPartyId))
                    : messageHelper.DescribeStaff(m.OtherPartyId, staff.GetValueOrDefault(m.OtherPartyId));

                return new RecentMessageViewModel
                {
                    OtherPartyId = otherParty.Id,
                    OtherPartyType = otherParty.Type,
                    OtherPartyName = otherParty.Name,
                    OtherPartyInitials = otherParty.Initials,
                    // The list has always shown staff as offline; only couriers carry a live status.
                    OtherPartyStatus = m.IsCourier ? otherParty.Status : "offline",
                    UnreadCount = stats.GetValueOrDefault((m.OtherPartyId, m.IsCourier))?.UnreadCount ?? 0,
                    LastMessage = m.UcmmMessage,
                    LastMessageTime = m.UcmmDate
                };
            })
            .OrderByDescending(c => c.LastMessageTime)
            .ToList();
    }

    /// <summary>
    /// Hides read conversations from the current staff member's list until a newer message arrives. The watermark
    /// is the conversation's newest message id read here, never a client value, and conversations with unread
    /// incoming messages are skipped. Returns the conversations that were archived.
    /// </summary>
    public async Task<IReadOnlyList<ConversationKey>> ArchiveConversationsAsync(IReadOnlyCollection<ConversationKey> conversations)
    {
        var staffId = infoService.GetStaffId();
        var (courierIds, staffIds) = SplitByType(conversations);

        var requested = PartnerMessages(Context.TucManualMessages, staffId, clock.TenantNow.AddDays(-RecentMessageDays))
            .Where(m => (m.IsCourier && courierIds.Contains(m.OtherPartyId))
                        || (!m.IsCourier && staffIds.Contains(m.OtherPartyId)));
        var archivedAtUtc = clock.UtcNow;
        var rows = (await ConversationStats(requested))
            .Where(s => s.Value.UnreadCount == 0)
            .Select(s => new StaffConversationArchive
            {
                StaffId = staffId,
                OtherPartyId = s.Key.OtherPartyId,
                OtherPartyType = (byte)(s.Key.IsCourier ? OtherMessagePartyType.Courier : OtherMessagePartyType.Staff),
                ArchivedThroughMessageId = s.Value.MaxMessageId,
                ArchivedAtUtc = archivedAtUtc
            })
            .ToList();

        var archived = rows
            .Select(r => new ConversationKey(r.OtherPartyId, (OtherMessagePartyType)r.OtherPartyType))
            .ToList();
        if (archived.Count == 0)
        {
            return archived;
        }

        var (archivedCourierIds, archivedStaffIds) = SplitByType(archived);

        try
        {
            // The retrying execution strategy rejects user-initiated transactions unless they run inside it.
            await Context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await Context.Database.BeginTransactionAsync();
                await ArchiveRowsFor(staffId, archivedCourierIds, archivedStaffIds).ExecuteDeleteAsync();
                Context.StaffConversationArchives.AddRange(rows);
                await Context.SaveChangesAsync();
                await transaction.CommitAsync();
            });
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2627 or 2601 })
        {
            // An overlapping archive inserted first and this batch rolled back, so report only what is archived now.
            Log.Information(e, "Concurrent archive by staff {StaffId} overlapped these conversations", staffId);
            archived = (await ArchiveRowsFor(staffId, archivedCourierIds, archivedStaffIds)
                    .Select(a => new { a.OtherPartyId, a.OtherPartyType })
                    .ToListAsync())
                .Select(a => new ConversationKey(a.OtherPartyId, (OtherMessagePartyType)a.OtherPartyType))
                .ToList();
        }
        finally
        {
            // ExecuteDelete bypasses the change tracker, so a later archive on this context would clash with these keys.
            rows.ForEach(r => Context.Entry(r).State = EntityState.Detached);
        }

        return archived;
    }

    public async Task UnarchiveConversationsAsync(IReadOnlyCollection<ConversationKey> conversations)
    {
        var (courierIds, staffIds) = SplitByType(conversations);
        await ArchiveRowsFor(infoService.GetStaffId(), courierIds, staffIds).ExecuteDeleteAsync();
    }

    private static (List<int> CourierIds, List<int> StaffIds) SplitByType(IReadOnlyCollection<ConversationKey> conversations) =>
    (
        conversations.Where(c => c.OtherPartyType == OtherMessagePartyType.Courier).Select(c => c.OtherPartyId).Distinct().ToList(),
        conversations.Where(c => c.OtherPartyType == OtherMessagePartyType.Staff).Select(c => c.OtherPartyId).Distinct().ToList()
    );

    private IQueryable<StaffConversationArchive> ArchiveRowsFor(int staffId, List<int> courierIds, List<int> staffIds) =>
        Context.StaffConversationArchives.Where(a => a.StaffId == staffId
            && ((a.OtherPartyType == (byte)OtherMessagePartyType.Courier && courierIds.Contains(a.OtherPartyId))
                || (a.OtherPartyType == (byte)OtherMessagePartyType.Staff && staffIds.Contains(a.OtherPartyId))));

    internal sealed class ConversationStatRow
    {
        public int OtherPartyId { get; init; }
        public bool IsCourier { get; init; }
        public int UnreadCount { get; init; }
        public int MaxMessageId { get; init; }
    }

    internal static IQueryable<ConversationStatRow> ConversationStatsQuery(IQueryable<PartnerMessage> partnerMessages) =>
        partnerMessages
            .GroupBy(m => new { m.OtherPartyId, m.IsCourier })
            .Select(g => new ConversationStatRow
            {
                OtherPartyId = g.Key.OtherPartyId,
                IsCourier = g.Key.IsCourier,
                UnreadCount = g.Count(m => m.IsUnreadIncoming),
                MaxMessageId = g.Max(m => m.UcmmId)
            });

    private static async Task<Dictionary<(int OtherPartyId, bool IsCourier), ConversationStatRow>> ConversationStats(
        IQueryable<PartnerMessage> partnerMessages) =>
        (await ConversationStatsQuery(partnerMessages).ToListAsync())
        .ToDictionary(s => (s.OtherPartyId, s.IsCourier));

    internal sealed class PartnerMessage
    {
        public int UcmmId { get; init; }
        public string UcmmMessage { get; init; }
        public DateTime UcmmDate { get; init; }
        public int OtherPartyId { get; init; }
        public bool IsCourier { get; init; }
        public bool IsUnreadIncoming { get; init; }
    }

    /// <summary>
    /// The current staff member's recent messages, each keyed by the other party. The key is never null:
    /// EF drops null-keyed groups from a per-group First() (dotnet/efcore#29240).
    /// </summary>
    internal static IQueryable<PartnerMessage> PartnerMessages(
        IQueryable<TucManualMessage> messages, int staffId, DateTime cutoffDate) =>
        messages
            .Where(m => m.UcmmDate >= cutoffDate)
            .ForStaff(staffId)
            .Select(m => new PartnerMessage
            {
                UcmmId = m.UcmmId,
                UcmmMessage = m.UcmmMessage,
                UcmmDate = m.UcmmDate,
                OtherPartyId = m.UcmmSendFromStaffId == staffId
                    ? m.UcmmSendToCourierId ?? m.UcmmSendToStaffId ?? 0
                    : m.UcmmSendFromCourierId ?? m.UcmmSendFromStaffId ?? 0,
                IsCourier = m.UcmmSendFromStaffId == staffId
                    ? m.UcmmSendToCourierId != null
                    : m.UcmmSendFromCourierId != null,
                IsUnreadIncoming = m.UcmmSendToStaffId == staffId && !m.Read
            })
            .Where(m => m.OtherPartyId > 0);

    /// <summary>
    /// Top-1-per-group, which EF translates to ROW_NUMBER(). Kept apart from the unread count:
    /// combining Count() and First() over this computed key in one projection doesn't translate.
    /// </summary>
    internal static IQueryable<PartnerMessage> LatestMessagePerPartner(IQueryable<PartnerMessage> partnerMessages) =>
        partnerMessages
            .GroupBy(m => new { m.OtherPartyId, m.IsCourier })
            .Select(g => g
                .OrderByDescending(m => m.UcmmDate)
                .ThenByDescending(m => m.UcmmId)
                .First());

    public async Task<IReadOnlyList<ChatMessageViewModel>> GetMessagesByCourierIdAsync(int courierId, int staffId,
        int limit = 200)
    {
        // Upstream NP rule; for a branch-limited staff member CurrentBypassFilters is false and TucCouriers carries the
        // branch courier filter, so the same check also limits them to couriers in their list.
        if (!Context.CurrentBypassFilters
            && (staffId != infoService.GetStaffId() || !await Context.TucCouriers.AnyAsync(c => c.UccrId == courierId)))
        {
            return [];
        }

        return await Context.TucManualMessages
            .BetweenStaffAndCourier(staffId, courierId)
            .OrderByDescending(m => m.UcmmDate)
            .Take(limit)
            .OrderBy(m => m.UcmmDate)
            .ThenBy(m => m.UcmmId)
            .Select(m => new ChatMessageViewModel
            {
                MessageId = m.UcmmId,
                SendFromStaffId = m.UcmmSendFromStaffId,
                SendToStaffId = m.UcmmSendToStaffId,
                SendFromCourierId = m.UcmmSendFromCourierId,
                SendToCourierId = m.UcmmSendToCourierId,
                Message = m.UcmmMessage,
                MessageTime = m.UcmmDate,
                Read = m.Read,
                ReadTime = m.TimeRead,
                Sent = m.UcmmSent,
                IsSender = m.UcmmSendFromStaffId == staffId
            })
            .ToListAsync();
    }

    public async Task<IReadOnlyList<ChatMessageViewModel>> GetMessagesByStaffIdAsync(int otherStaffId,
        int currentStaffId, int limit = 200) =>
        await Context.TucManualMessages
            .BetweenStaff(currentStaffId, otherStaffId)
            .OrderByDescending(m => m.UcmmDate)
            .Take(limit)
            .OrderBy(m => m.UcmmDate)
            .ThenBy(m => m.UcmmId)
            .Select(m => new ChatMessageViewModel
            {
                MessageId = m.UcmmId,
                SendFromStaffId = m.UcmmSendFromStaffId,
                SendToStaffId = m.UcmmSendToStaffId,
                SendFromCourierId = m.UcmmSendFromCourierId,
                SendToCourierId = m.UcmmSendToCourierId,
                Message = m.UcmmMessage,
                MessageTime = m.UcmmDate,
                Read = m.Read,
                ReadTime = m.TimeRead,
                Sent = m.UcmmSent,
                IsSender = m.UcmmSendFromStaffId == currentStaffId
            })
            .ToListAsync();

    public async Task SendMessageAsync(SendMessageRequest request)
    {
        var currentDate = clock.TenantNow;
        var staffId = infoService.GetStaffId();
        var isUsTenant = infoService.IsUsTenant();

        // Validate that exactly one recipient is specified
        if ((request.SendToStaffId.HasValue ? 1 : 0) + (request.SendToCourierId.HasValue ? 1 : 0) != 1)
        {
            throw new ArgumentException("Must specify exactly one recipient (either SendToStaffId or SendToCourierId)",
                nameof(request));
        }

        ArgumentException.ThrowIfNullOrEmpty(request.Message);

        var message = new TucManualMessage
        {
            UcmmDate = currentDate,
            UcmmCreatedAtUtc = clock.UtcNow,
            UcmmSendFromStaffId = staffId,
            UcmmAttempts = 0,
            UcmmMessage = request.Message
        };

        if (request.SendToCourierId.HasValue)
        {
            await HandleCourierMessageAsync(message, request.SendToCourierId.Value, request.MessageType, isUsTenant,
                currentDate.Date);
        }
        else if (request.SendToStaffId.HasValue)
        {
            await ThrowUnlessNetworkPartnerIsReplyingAsync(request.SendToStaffId.Value, staffId);
            HandleStaffMessage(message, request.SendToStaffId.Value);
        }

        await Context.TucManualMessages.AddAsync(message);
        try
        {
            await Context.SaveChangesAsync();
        }
        catch
        {
            Context.Entry(message).State = EntityState.Detached;
            throw;
        }
    }

    public async Task SendMultipleMessagesAsync(SendMultipleMessageRequest request)
    {
        var currentDate = clock.TenantNow;
        var currentStaffId = infoService.GetStaffId();
        var isUsTenant = infoService.IsUsTenant();
        List<TucManualMessage> messages = [];

        // Batch-load courier data for all recipients in a single query (avoids N+1)
        if (request.SendToCourierIds.Count > 0)
        {
            var courierDataMap = await (from courier in Context.TucCouriers
                where request.SendToCourierIds.Contains(courier.UccrId) && courier.Active
                join loginOut in Context.TblCourierLogInOuts
                    on courier.CourierLogInOutId equals loginOut.CourierLogInOutId into loginGroup
                from login in loginGroup.DefaultIfEmpty()
                select new CourierDataDto
                {
                    CourierId = courier.UccrId,
                    Code = courier.Code,
                    PersonalMobile = courier.PersonalMobile,
                    UccrMobile = courier.UccrMobile,
                    IsLoggedInToday = login != null &&
                                      login.LogInTime.Date == currentDate.Date &&
                                      !login.LogOutTime.HasValue
                }).ToDictionaryAsync(c => c.CourierId);

            foreach (var courierId in request.SendToCourierIds)
            {
                if (!courierDataMap.TryGetValue(courierId, out var courierData))
                {
                    throw new ArgumentException($"Courier {courierId} not found or inactive", nameof(request));
                }

                var message = new TucManualMessage
                {
                    UcmmDate = currentDate,
                    UcmmCreatedAtUtc = clock.UtcNow,
                    UcmmSendFromStaffId = currentStaffId,
                    UcmmAttempts = 0,
                    UcmmMessage = request.Message,
                    UcmmSendToCourierId = courierId,
                    UcmmSendTo = courierId
                };

                var deliveryMethod = GetDeliveryMethod(request.MessageType, courierData.IsLoggedInToday);

                // Always set SendToMobile so SMPP_qryManualMessages can find the message
                var mobileNumber = !string.IsNullOrWhiteSpace(courierData.PersonalMobile)
                    ? courierData.PersonalMobile
                    : courierData.UccrMobile;

                if (!string.IsNullOrWhiteSpace(mobileNumber))
                {
                    message.SendToMobile = NormalizeMobileNumber(mobileNumber, isUsTenant, infoService.IsAuTenant());
                }

                if (deliveryMethod == MessageDeliveryType.App)
                {
                    message.Subject = "Courier Manager";
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(message.SendToMobile))
                    {
                        throw new ArgumentException($"Courier {courierData.Code} must have a mobile number to send SMS",
                            nameof(request));
                    }

                    message.Subject = $"SMS to Courier: {courierData.Code}";
                }

                messages.Add(message);
            }
        }

        foreach (var staffId in request.SendToStaffIds)
        {
            var message = new TucManualMessage
            {
                UcmmDate = currentDate,
                UcmmCreatedAtUtc = clock.UtcNow,
                UcmmSendFromStaffId = currentStaffId,
                UcmmAttempts = 0,
                UcmmMessage = request.Message
            };

            HandleStaffMessage(message, staffId);
            messages.Add(message);
        }

        await Context.TucManualMessages.AddRangeAsync(messages);
        await Context.SaveChangesAsync();
    }

    public async Task MarkMessagesAsReadAsync(int otherPartyId, OtherMessagePartyType otherPartyType)
    {
        var currentDate = clock.TenantNow;
        var currentStaffId = infoService.GetStaffId();

        var affectedRows = otherPartyType == OtherMessagePartyType.Courier
            ? await MarkCourierMessagesAsReadAsync(currentStaffId, otherPartyId, currentDate)
            : await MarkStaffMessagesAsReadAsync(currentStaffId, otherPartyId, currentDate);

        if (affectedRows > 0)
        {
            var cacheKey = $"unread-messages:{infoService.GetCurrentTenantId()}:{currentStaffId}";
            cache?.Remove(cacheKey);
        }
    }

    public async Task<IReadOnlyList<Suggestion>> GetSavedQuickResponsesAsync()
    {
        var staffId = infoService.GetStaffId();

        var quickResponses = await Context.UserQuickResponses
            .Where(r => r.StaffId == staffId && r.IsActive == true)
            .Select(r => new Suggestion
            {
                Id = r.ResponseId,
                Text = r.Message
            })
            .ToListAsync();

        return quickResponses;
    }

    public async Task<int> AddNewQuickResponseAsync(SaveQuickResponseRequest data)
    {
        var staffId = infoService.GetStaffId();
        var response = new UserQuickResponse
        {
            StaffId = staffId,
            Message = data.Message,
            IsActive = true
        };

        await Context.UserQuickResponses.AddAsync(response);
        await Context.SaveChangesAsync();

        return response.ResponseId;
    }

    public async Task DeleteQuickResponseAsync(int responseId)
    {
        var staffId = infoService.GetStaffId();

        var rowsAffected = await Context.UserQuickResponses
            .Where(r => r.StaffId == staffId && r.ResponseId == responseId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.IsActive, false));

        if (rowsAffected == 0)
        {
            throw new ArgumentException($"Quick response with ID {responseId} not found for current staff member.",
                nameof(responseId));
        }
    }

    public async Task<IReadOnlyList<MessageContactOptionViewModel>> GetNewMessageContactOptionsAsync(string searchTerm)
    {
        var currentDate = clock.TenantNow;

        var couriers = await Context
            .TucCouriers.Where(c =>
                c.Active == true
                && EF.Functions.Like(c.Code + " " + c.UccrName + " " + c.UccrSurname, $"%{searchTerm}%")
            )
            .OrderBy(c => c.Code)
            .Take(50)
            .Select(c => new MessageContactOptionViewModel
            {
                Id = Guid.NewGuid(),
                RecordId = c.UccrId,
                Name = c.UccrName + " " + c.UccrSurname,
                OtherMessagePartyType = OtherMessagePartyType.Courier,
                Status = c.CourierLogInOut.LogOutTime != null && c.CourierLogInOut.LogOutTime < currentDate
                    ? "online"
                    : "offline"
            })
            .ToListAsync();

        var staff = Context.CurrentIsAgentScoped ? [] : await Context.TucStaffs
            .Where(s => s.UcstActive == true
                        && EF.Functions.Like(s.UcstFirstName + " " + s.UcstLastName, $"%{searchTerm}%"))
            .OrderBy(s => s.UcstFirstName)
            .Take(50)
            .Select(s => new MessageContactOptionViewModel
            {
                Id = Guid.NewGuid(),
                RecordId = s.UcstId,
                Name = s.UcstFirstName + " " + s.UcstLastName,
                OtherMessagePartyType = OtherMessagePartyType.Staff,
                Status = "unknown"
            })
            .ToListAsync();

        var results = couriers.Concat(staff).ToList();
        return results;
    }

    private async Task<int> MarkCourierMessagesAsReadAsync(int staffId, int fromCourierId, DateTime readTime) =>
        await Context.TucManualMessages
            .Where(m => m.UcmmSendToStaffId == staffId &&
                        !m.Read &&
                        m.UcmmSendFromCourierId == fromCourierId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.Read, true)
                .SetProperty(m => m.TimeRead, readTime));

    private async Task<int> MarkStaffMessagesAsReadAsync(int staffId, int fromStaffId, DateTime readTime) =>
        await Context.TucManualMessages
            .Where(m => m.UcmmSendToStaffId == staffId &&
                        !m.Read &&
                        m.UcmmSendFromStaffId == fromStaffId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.Read, true)
                .SetProperty(m => m.TimeRead, readTime));

    private async Task HandleCourierMessageAsync(TucManualMessage message, int sendToCourierId, int messageType,
        bool isUsTenant,
        DateTime currentDate)
    {
        var courierData = await Context.TucCouriers
            .Where(c => c.UccrId == sendToCourierId && c.Active == true)
            .Select(c => new CourierDataDto
            {
                CourierId = c.UccrId,
                Code = c.Code,
                PersonalMobile = c.PersonalMobile,
                UccrMobile = c.UccrMobile,
                IsLoggedInToday = c.CourierLogInOut != null &&
                                  c.CourierLogInOut.LogInTime.Date == currentDate &&
                                  !c.CourierLogInOut.LogOutTime.HasValue
            }).FirstOrDefaultAsync();

        ArgumentNullException.ThrowIfNull(courierData);

        var deliveryMethod = GetDeliveryMethod(messageType, courierData.IsLoggedInToday);

        message.UcmmSendToCourierId = sendToCourierId;
        message.UcmmSendTo = sendToCourierId;

        // Always set SendToMobile so SMPP_qryManualMessages can find the message
        // even if the tucCourier JOIN fails (e.g. uccrMobile is NULL)
        var mobileNumber = !string.IsNullOrWhiteSpace(courierData.PersonalMobile)
            ? courierData.PersonalMobile
            : courierData.UccrMobile;

        if (!string.IsNullOrWhiteSpace(mobileNumber))
        {
            message.SendToMobile = NormalizeMobileNumber(mobileNumber, isUsTenant, infoService.IsAuTenant());
        }

        if (deliveryMethod == MessageDeliveryType.App)
        {
            message.Subject = "Courier Manager";
        }
        else // SMS
        {
            if (string.IsNullOrWhiteSpace(message.SendToMobile))
            {
                throw new ArgumentException($"Courier {courierData.Code} must have a mobile number to send SMS",
                    nameof(sendToCourierId));
            }

            message.Subject = $"SMS to Courier: {courierData.Code}";
        }
    }

    // Network partners and client drivers can't browse the tenant's staff, so they may only answer staff who wrote to them.
    private async Task ThrowUnlessNetworkPartnerIsReplyingAsync(int toStaffId, int fromStaffId)
    {
        if (Context.CurrentIsAgentScoped
            && !await Context.TucManualMessages.AnyAsync(m =>
                m.UcmmSendFromStaffId == toStaffId && m.UcmmSendToStaffId == fromStaffId))
        {
            throw new UnauthorizedAccessException("Message not sent. You can only reply to staff who've messaged you.");
        }
    }

    private static void HandleStaffMessage(TucManualMessage message, int sendToStaffId)
    {
        message.UcmmSendToStaffId = sendToStaffId;
        message.Subject = "Staff Message";
    }

    private static MessageDeliveryType GetDeliveryMethod(int messageType, bool isLoggedInToday) =>
        messageType switch
        {
            1 => MessageDeliveryType.App,
            2 => MessageDeliveryType.Sms,
            3 => isLoggedInToday ? MessageDeliveryType.App : MessageDeliveryType.Sms,
            _ => throw new ArgumentException($"Invalid message type: {messageType}", nameof(messageType))
        };

    internal static string NormalizeMobileNumber(string phoneNumber, bool isUsTenant, bool isAuTenant = false)
    {
        if (string.IsNullOrWhiteSpace(phoneNumber))
        {
            return phoneNumber;
        }

        var normalized = phoneNumber.Replace(" ", string.Empty);

        if (isUsTenant)
        {
            return normalized.Replace("+1", string.Empty);
        }

        return normalized.Replace(isAuTenant ? "+61" : "+64", "0");
    }

    private class CourierDataDto
    {
        public int CourierId { get; init; }
        public string Code { get; init; }
        public string PersonalMobile { get; init; }
        public string UccrMobile { get; init; }
        public bool IsLoggedInToday { get; init; }
    }
}