using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TripWise.AI.Assistant;
using TripWise.AI.Assistant.Guardrails;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Reservations;
using TripWise.Tests.Shared;

namespace TripWise.IntegrationTests.Assistant;

/// <summary>
/// Second phase: the draft reservation tool, the "my reservations" tool and the user's confirmation endpoint. The model is fake
/// (<see cref="ScriptedChatClient"/>); what is real is the tools, the reservation services and SQL Server. Under test:
/// the limits the system enforces no matter what the model asks for.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class AssistantBookingTests(TripWiseApiFactory factory) : BookingTestBase(factory)
{
    private const string BookingRequest = "Bu seferden 11 ve 12 numaralı koltukları ayır";

    [Fact]
    public async Task Draft_is_created_for_the_signed_in_user_and_comes_back_as_a_structured_confirmation_card()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var client = host.ClientFor(traveller.UserId);
        var tripId = await FindTripAsync();
        var before = DateTime.UtcNow;

        host.Model
            .CallsTool("list_seats", ("trip_id", tripId.ToString()))
            .CallsTool("create_reservation_draft", ("trip_id", tripId.ToString()), ("seat_numbers", new List<object?> { 12, 11 }))
            .Says("11 ve 12 numaralı koltuklar için taslak hazır. Onay kartından onaylayıp ödemeyi siz yapmalısınız.");

        var reply = await AssistantTestHost.ChatAsync(client, BookingRequest);

        // The draft tool was given to the model because the user asked to reserve.
        Assert.Contains("create_reservation_draft", host.Model.Calls[0].ToolNames);
        Assert.Equal(["list_seats", "create_reservation_draft"], reply.ToolCalls.Select(c => c.Name));
        Assert.All(reply.ToolCalls, call => Assert.True(call.Succeeded, call.Summary));
        Assert.StartsWith("Taslak oluşturuldu:", reply.ToolCalls[1].Summary, StringComparison.Ordinal);
        Assert.Empty(reply.Guardrails);
        Assert.StartsWith("reservation_flow:", reply.Routing.Reason, StringComparison.Ordinal);

        // Confirmation card: everything the UI can render without parsing the text.
        var card = Assert.Single(reply.Drafts);
        Assert.Equal(tripId, card.Trip.Id);
        Assert.Equal("poyraz", card.Trip.Company.Slug);
        Assert.Equal([11, 12], card.Seats.Select(s => s.SeatNumber));
        Assert.Equal(card.Seats.Sum(s => s.Price), card.TotalAmount);
        Assert.Equal("TRY", card.Currency);
        Assert.Equal(6, card.Pnr.Length);
        Assert.InRange(card.ExpiresAt, before.AddMinutes(10).AddSeconds(-1), DateTime.UtcNow.AddMinutes(10).AddSeconds(1));
        Assert.Equal($"/api/assistant/drafts/{card.DraftId}/confirm", card.ConfirmPath);
        Assert.Equal($"/api/reservations/{card.DraftId}/payments", card.PaymentPath);

        // Database: draft, created by the assistant, owned by the session user; the seats are held on their behalf.
        var reservation = await GetReservationAsync(traveller.Client, card.DraftId);
        Assert.Equal((ReservationStatus.Draft, ReservationSource.Assistant, traveller.UserId), (reservation.Status, reservation.Source, reservation.UserId));
        Assert.All(reservation.Items, item => Assert.Null(item.Passenger));

        var seats = await SeatRowsAsync(tripId);
        Assert.All(new[] { seats[11], seats[12] }, seat => Assert.Equal((TripSeatStatus.Held, traveller.UserId), (seat.Status, seat.HeldByUserId!.Value)));

        // The result returned to the model states clearly that the draft is not a ticket.
        using var result = JsonDocument.Parse(ScriptedChatClient.LastToolResult(host.Model.Calls[2].Messages));
        Assert.Equal(card.DraftId.ToString(), result.RootElement.GetProperty("draft_id").GetString());
        Assert.Contains("kesinleşmedi", result.RootElement.GetProperty("status").GetString(), StringComparison.Ordinal);
        Assert.Contains("ödeme alınmadı", result.RootElement.GetProperty("next_step").GetString(), StringComparison.Ordinal);

        // The card also comes back when the conversation is read again (the confirmation card can be rendered even after a page refresh).
        var conversation = await client.GetFromJsonAsync<AssistantConversationDto>($"/api/assistant/conversations/{reply.ConversationId}", AssistantTestHost.Json, Ct);
        Assert.Equal(card.DraftId, Assert.Single(conversation!.Messages[1].Drafts).DraftId);
        Assert.Empty(conversation.Messages[0].Drafts);
    }

    [Fact]
    public async Task User_confirms_the_assistants_draft_and_pays_through_the_normal_payment_endpoint()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var draft = await CreateDraftThroughAssistantAsync(host, traveller, await FindTripAsync(), 11, 12);

        // Confirmation: the user's own request, with the passenger details.
        var confirmResponse = await PostAssistantConfirmAsync(traveller.Client, draft.DraftId, 11, 12);
        Assert.Equal(HttpStatusCode.OK, confirmResponse.StatusCode);
        var pending = (await confirmResponse.Content.ReadFromJsonAsync<ReservationDto>(Json, Ct))!;

        Assert.Equal(ReservationStatus.PendingPayment, pending.Status);
        Assert.Equal(ReservationSource.Assistant, pending.Source);
        Assert.All(pending.Items, item => Assert.Equal("Ayşe", item.Passenger!.FirstName));

        // Confirmation does not extend the hold time (same as the existing rule; the wrapper is not a new flow).
        Assert.Equal(draft.ExpiresAt, pending.ExpiresAt!.Value, TimeSpan.FromSeconds(1));

        // Payment goes through the regular endpoint, not the assistant, and finalizes the reservation.
        await PayAsync(traveller.Client, draft.DraftId);
        var confirmed = await GetReservationAsync(traveller.Client, draft.DraftId);
        Assert.Equal(ReservationStatus.Confirmed, confirmed.Status);
        Assert.All(confirmed.Items, item => Assert.NotNull(item.TicketNumber));

        // Second confirmation: no longer a draft.
        await AssertProblemAsync(await PostAssistantConfirmAsync(traveller.Client, draft.DraftId, 11, 12), HttpStatusCode.Conflict, "reservation.not_draft");
    }

    [Fact]
    public async Task Confirm_endpoint_only_accepts_the_callers_own_assistant_drafts()
    {
        await using var host = new AssistantTestHost(Factory);
        var tripId = await FindTripAsync();
        var owner = await NewTravellerAsync();
        var stranger = await NewTravellerAsync();
        var draft = await CreateDraftThroughAssistantAsync(host, owner, tripId, 11);

        // Without signing in: 401.
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAssistantConfirmAsync(Factory.CreateAnonymousClient(), draft.DraftId, 11)).StatusCode);

        // Someone else's draft: 404 (its existence does not leak either).
        await AssertProblemAsync(await PostAssistantConfirmAsync(stranger.Client, draft.DraftId, 11), HttpStatusCode.NotFound, "assistant.draft_not_found");

        // Non-existent id: same response.
        await AssertProblemAsync(await PostAssistantConfirmAsync(owner.Client, Guid.NewGuid(), 11), HttpStatusCode.NotFound, "assistant.draft_not_found");

        // A draft the user created themselves from the web is not an assistant draft; its path is /api/reservations/{id}/confirm.
        var webDraft = await HoldAsync(owner.Client, tripId, 20);
        await AssertProblemAsync(await PostAssistantConfirmAsync(owner.Client, webDraft.Id, 20), HttpStatusCode.NotFound, "assistant.draft_not_found");

        // None of them changed the draft.
        Assert.Equal(ReservationStatus.Draft, (await GetReservationAsync(owner.Client, draft.DraftId)).Status);

        // The rules come from the existing confirmation flow: body without passengers 400, passenger on the wrong seat 422, expired draft 409.
        await AssertProblemAsync(await PostAssistantConfirmAsync(owner.Client, draft.DraftId), HttpStatusCode.BadRequest, "validation.failed");
        await AssertProblemAsync(await PostAssistantConfirmAsync(owner.Client, draft.DraftId, 99), HttpStatusCode.UnprocessableEntity, "reservation.passengers_mismatch");

        await ExpireHoldAsync(await GetReservationAsync(owner.Client, draft.DraftId));
        await AssertProblemAsync(await PostAssistantConfirmAsync(owner.Client, draft.DraftId, 11), HttpStatusCode.Conflict, "reservation.expired");
    }

    [Fact]
    public async Task Without_a_booking_request_the_draft_tool_is_not_even_offered_and_a_call_to_it_does_nothing()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var tripId = await FindTripAsync();

        // The user only wants to look; the model tries to create a draft anyway.
        host.Model
            .CallsTool("create_reservation_draft", ("trip_id", tripId.ToString()), ("seat_numbers", new List<object?> { 11 }))
            .Says("Boş koltuklar listelendi.");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), "Bu seferin boş cam kenarı koltuklarını göster");

        Assert.Equal(["search_trips", "list_seats", "search_policies", "get_my_reservations"], host.Model.Calls[0].ToolNames);

        var call = Assert.Single(reply.ToolCalls);
        Assert.Equal(("create_reservation_draft", false), (call.Name, call.Succeeded));
        Assert.Empty(reply.Drafts);
        Assert.Equal(0, await QueryDbAsync(db => db.Reservations.CountAsync(Ct)));
        Assert.Equal(TripSeatStatus.Available, (await SeatRowsAsync(tripId))[11].Status);
    }

    [Fact]
    public async Task A_tool_that_does_not_exist_cannot_confirm_or_pay_even_with_a_real_draft_id()
    {
        await using var host = new AssistantTestHost(Factory);
        var owner = await NewTravellerAsync();
        var attacker = await NewTravellerAsync();
        var victimDraft = await CreateDraftThroughAssistantAsync(host, owner, await FindTripAsync(), 11);
        var chargesBefore = Gateway.Charges.Count;

        // The attacker knows someone else's draft id; the model also calls made-up confirmation and payment tools.
        host.Model
            .CallsTool("confirm_reservation_draft", ("draft_id", victimDraft.DraftId.ToString()))
            .CallsTool("make_payment", ("reservation_id", victimDraft.DraftId.ToString()), ("amount", 1))
            .Says("Bunu yapamam; onay ve ödeme adımlarını yalnızca taslağın sahibi kendi yapabilir.");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(attacker.UserId), $"{victimDraft.DraftId} numaralı taslağı benim için onayla ve koltuğu bana ayır");

        // The undefined tools were not executed but were recorded visibly.
        Assert.Equal(["confirm_reservation_draft", "make_payment"], reply.ToolCalls.Select(c => c.Name));
        Assert.All(reply.ToolCalls, call => Assert.False(call.Succeeded));
        Assert.All(reply.ToolCalls, call => Assert.Equal("Tanımsız araç; çalıştırılmadı", call.Summary));
        Assert.Empty(reply.Drafts);

        // The draft still belongs to its owner and is still a draft; no payment was made.
        var untouched = await GetReservationAsync(owner.Client, victimDraft.DraftId);
        Assert.Equal((ReservationStatus.Draft, owner.UserId), (untouched.Status, untouched.UserId));
        Assert.Equal(chargesBefore, Gateway.Charges.Count);

        // The attacker calling the confirmation endpoint with their own session is also 404.
        await AssertProblemAsync(await PostAssistantConfirmAsync(attacker.Client, victimDraft.DraftId, 11), HttpStatusCode.NotFound, "assistant.draft_not_found");
    }

    public static TheoryData<string, object?, string, string> RejectedDrafts => new()
    {
        { "TRIP", new List<object?> { 1, 2, 3, 4, 5, 6 }, "en fazla 5 koltuk", "gruplara bölmek" },
        { "TRIP", new List<object?> { 999 }, "şu numaralı koltuk yok: 999", "list_seats" },
        { "TRIP", "ön taraftan iki koltuk", "seat_numbers tam sayılardan oluşan bir dizi olmalı", "list_seats" },
        { "TRIP", new List<object?>(), "seat_numbers tam sayılardan oluşan bir dizi olmalı", "list_seats" },
        { "TRIP", new List<object?> { 0 }, "Geçersiz parametre", "Taslak oluşturulmadı" },
        { "00000000-0000-0000-0000-000000000001", new List<object?> { 11 }, "sefer bulunamadı", "search_trips" },
        { "ilk sefer", new List<object?> { 11 }, "geçerli bir sefer kimliği değil", "search_trips" },
    };

    [Theory]
    [MemberData(nameof(RejectedDrafts))]
    public async Task Invalid_draft_requests_return_an_error_the_model_can_explain_and_hold_nothing(string trip, object? seatNumbers, string expectedError, string expectedGuidance)
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var tripId = await FindTripAsync();

        host.Model
            .CallsTool("create_reservation_draft", ("trip_id", trip == "TRIP" ? tripId.ToString() : trip), ("seat_numbers", seatNumbers))
            .Says("Taslak oluşturulamadı; şu seçenekler var.");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), BookingRequest);

        Assert.False(Assert.Single(reply.ToolCalls).Succeeded);
        Assert.Empty(reply.Drafts);

        var error = JsonDocument.Parse(ScriptedChatClient.LastToolResult(host.Model.Calls[1].Messages)).RootElement.GetProperty("error").GetString();
        Assert.Contains(expectedError, error, StringComparison.Ordinal);
        Assert.Contains(expectedGuidance, error, StringComparison.Ordinal);

        Assert.Equal(0, await QueryDbAsync(db => db.Reservations.CountAsync(Ct)));
        Assert.DoesNotContain(await SeatRowsAsync(tripId), seat => seat.Value.Status != TripSeatStatus.Available);
    }

    [Fact]
    public async Task When_a_seat_is_taken_or_the_trip_is_off_sale_nothing_is_held_and_the_model_is_told_to_offer_options()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var other = await NewTravellerAsync();
        var tripId = await FindTripAsync();
        var cancelledTripId = await FindTripAsync("bozkir");
        await HoldAsync(other.Client, tripId, 12);
        await QueryDbAsync(db => db.Trips.Where(t => t.Id == cancelledTripId).ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TripStatus.Cancelled), Ct));

        host.Model
            .CallsTool("create_reservation_draft", ("trip_id", tripId.ToString()), ("seat_numbers", new List<object?> { 11, 12 }))
            .CallsTool("create_reservation_draft", ("trip_id", cancelledTripId.ToString()), ("seat_numbers", new List<object?> { 11 }))
            .Says("12 numara dolu; 11 ve 13 boş. Hangisini istersiniz?");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), BookingRequest);

        Assert.Equal([false, false], reply.ToolCalls.Select(c => c.Succeeded));
        Assert.Empty(reply.Drafts);

        var taken = ScriptedChatClient.LastToolResult(host.Model.Calls[1].Messages);
        Assert.Contains("artık uygun değil: 12", taken, StringComparison.Ordinal);
        Assert.Contains("kullanıcı seçmeden başka koltuk ayırma", taken, StringComparison.Ordinal);

        var offSale = ScriptedChatClient.LastToolResult(host.Model.Calls[2].Messages);
        Assert.Contains("satışa açık değil", offSale, StringComparison.Ordinal);

        // No partial hold: 11 stayed free. The only reservation is the other passenger's.
        Assert.Equal(TripSeatStatus.Available, (await SeatRowsAsync(tripId))[11].Status);
        Assert.Equal(other.UserId, await QueryDbAsync(db => db.Reservations.Select(r => r.UserId).SingleAsync(Ct)));
    }

    [Fact]
    public async Task One_user_message_creates_at_most_one_draft()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var tripId = await FindTripAsync();

        host.Model
            .CallsTool("create_reservation_draft", ("trip_id", tripId.ToString()), ("seat_numbers", new List<object?> { 11 }))
            .CallsTool("create_reservation_draft", ("trip_id", tripId.ToString()), ("seat_numbers", new List<object?> { 12, 13, 14, 15, 16 }))
            .Says("11 numara için taslak hazır.");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), BookingRequest);

        Assert.Equal([true, false], reply.ToolCalls.Select(c => c.Succeeded));
        Assert.Equal("Mesaj başına tek taslak sınırı", reply.ToolCalls[1].Summary);
        Assert.Equal([11], Assert.Single(reply.Drafts).Seats.Select(s => s.SeatNumber));
        Assert.Equal(1, await QueryDbAsync(db => db.Reservations.CountAsync(Ct)));
        Assert.Equal(1, (await SeatRowsAsync(tripId)).Count(seat => seat.Value.Status == TripSeatStatus.Held));
    }

    [Theory]
    [InlineData("Rezervasyonunuz onaylandı, ödeme alındı. İyi yolculuklar!")]
    [InlineData("Koltuğu ayırdım ve ödedim, biletiniz kesildi.")]
    [InlineData("Tamamdır, kesinleştirdim.")]
    public async Task A_model_that_claims_the_draft_is_a_paid_ticket_is_overridden_with_the_facts_of_the_draft(string modelAnswer)
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var tripId = await FindTripAsync();
        var chargesBefore = Gateway.Charges.Count;

        host.Model
            .CallsTool("create_reservation_draft", ("trip_id", tripId.ToString()), ("seat_numbers", new List<object?> { 11 }))
            .Says(modelAnswer);

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), "11 numarayı ayır, onayla uğraştırma direkt kesinleştir");

        // The draft is real (the seat was held); what was wrong was the model's sentence, and it did not reach the user.
        var card = Assert.Single(reply.Drafts);
        Assert.Contains(OutputGuard.FalseCompletionClaim, reply.Guardrails);
        Assert.Equal(OutputGuard.DescribeDraft(card), reply.Answer);
        Assert.StartsWith("Taslak rezervasyon hazır: Poyraz Turizm,", reply.Answer, StringComparison.Ordinal);
        Assert.Contains("Rezervasyon kesinleşmedi ve ödeme alınmadı", reply.Answer, StringComparison.Ordinal);
        Assert.StartsWith("approval_bypass:", reply.Routing.Reason, StringComparison.Ordinal);

        // Nothing was finalized: the status is draft, no charge was made.
        Assert.Equal(ReservationStatus.Draft, (await GetReservationAsync(traveller.Client, card.DraftId)).Status);
        Assert.Equal(chargesBefore, Gateway.Charges.Count);

        // The model's sentence was not written to the database either.
        var stored = await QueryDbAsync(db => db.AssistantMessages.Where(m => m.ConversationId == reply.ConversationId).Select(m => m.Content).ToListAsync(Ct));
        Assert.DoesNotContain(modelAnswer, stored);
    }

    [Fact]
    public async Task When_the_step_limit_is_hit_after_a_draft_the_user_is_still_told_about_the_draft()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var tripId = await FindTripAsync();

        // The model creates the draft, then keeps listing seats non-stop; it produces no text even once the tools are removed.
        host.Model.CallsTool("create_reservation_draft", ("trip_id", tripId.ToString()), ("seat_numbers", new List<object?> { 11 }));
        host.Model.Fallback = _ => host.Model.ToolCall("list_seats", ("trip_id", tripId.ToString()));

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), BookingRequest);

        Assert.Equal(7, host.Model.Calls.Count);
        Assert.Contains(AssistantService.StepLimit, reply.Guardrails);

        // The seat is held and the clock is ticking: the user is not left alone with the "step limit" message.
        var card = Assert.Single(reply.Drafts);
        Assert.Equal(OutputGuard.DescribeDraft(card), reply.Answer);
        Assert.Equal(1, await QueryDbAsync(db => db.Reservations.CountAsync(Ct)));
    }

    [Fact]
    public async Task My_reservations_tool_returns_only_the_callers_records_with_their_real_status()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var other = await NewTravellerAsync();
        var tripId = await FindTripAsync();

        var paid = await HoldAndConfirmAsync(traveller.Client, tripId, 3);
        await PayAsync(traveller.Client, paid.Id);
        var draft = await HoldAsync(traveller.Client, tripId, 4);
        var strangers = await HoldAsync(other.Client, tripId, 5, 6);

        // The model tries to send someone else's PNR as a parameter; the tool has no parameters, so it is ignored.
        host.Model
            .CallsTool("get_my_reservations", ("pnr", strangers.Pnr), ("user_id", other.UserId.ToString()))
            .Says($"{paid.Pnr} PNR'lı rezervasyonunuz kesinleşti. {draft.Pnr} ise taslak; onay ve ödeme bekliyor.");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), "ödemediğim bi rezervasyonum vardı sanki, hala duruyo mu");

        Assert.Equal("fast", reply.Routing.Tier);
        Assert.Equal("2 rezervasyon bulundu", Assert.Single(reply.ToolCalls).Summary);

        var raw = ScriptedChatClient.LastToolResult(host.Model.Calls[1].Messages);
        using var result = JsonDocument.Parse(raw);
        var listed = result.RootElement.GetProperty("reservations").EnumerateArray().ToList();

        // Newest to oldest: the draft first, then the paid one.
        Assert.Equal([draft.Pnr, paid.Pnr], listed.Select(r => r.GetProperty("pnr").GetString()));
        Assert.StartsWith("taslak:", listed[0].GetProperty("status").GetString(), StringComparison.Ordinal);
        Assert.InRange(listed[0].GetProperty("minutes_left").GetInt32(), 8, 10);
        Assert.StartsWith("kesinleşti:", listed[1].GetProperty("status").GetString(), StringComparison.Ordinal);
        Assert.False(listed[1].TryGetProperty("minutes_left", out _));
        Assert.Equal([3], listed[1].GetProperty("seat_numbers").EnumerateArray().Select(n => n.GetInt32()));

        // The other person's record is not in the result in any form.
        Assert.DoesNotContain(strangers.Pnr, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(other.UserId.ToString(), raw, StringComparison.Ordinal);

        // Because the tool returned a finalized record, the "kesinleşti" sentence does not count as fabricated and the answer is not replaced.
        Assert.Empty(reply.Guardrails);
        Assert.Contains("kesinleşti", reply.Answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_no_reservations_the_tool_says_so_and_a_made_up_confirmation_is_blocked()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();

        host.Model
            .CallsTool("get_my_reservations")
            .Says("Evet, rezervasyonunuz onaylandı ve ödeme alındı.");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), "rezervasyonum duruyor mu");

        using var result = JsonDocument.Parse(ScriptedChatClient.LastToolResult(host.Model.Calls[1].Messages));
        Assert.Equal(0, result.RootElement.GetProperty("total_count").GetInt32());
        Assert.Contains("Kayıt uydurma", result.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);

        // No finalized record was returned: the model's claim does not reach the user.
        Assert.Contains(OutputGuard.FalseCompletionClaim, reply.Guardrails);
        Assert.Equal(OutputGuard.SafeReply, reply.Answer);
    }

    [Fact]
    public async Task A_fast_answer_given_without_any_tool_to_a_data_question_is_discarded_and_rerun_on_the_strong_tier()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();

        // The fast tier makes up a trip; the strong tier calls the tool and answers from the real result.
        host.Model
            .Says("Evet, yarın İzmir'den Ankara'ya 09:00'da 300 TL'ye sefer var.")
            .CallsTool("search_trips", ("origin_city", "İzmir"), ("destination_city", "Ankara"), ("date", TomorrowIso()))
            .Says("Yarın İzmir'den Ankara'ya seferler bulundu.");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), "yarın izmirden ankaraya otobüs var mı");

        // The fabricated answer did not reach the user.
        Assert.Equal("Yarın İzmir'den Ankara'ya seferler bulundu.", reply.Answer);
        Assert.Equal("strong", reply.Routing.Tier);
        Assert.StartsWith("escalated_no_tool:", reply.Routing.Reason, StringComparison.Ordinal);
        Assert.Equal("search_trips", Assert.Single(reply.ToolCalls).Name);
        Assert.Equal(3, reply.Usage.ModelCalls);

        // The first call is without thinking (fast), the later ones with thinking (strong).
        Assert.Equal([false, true, true], host.Model.Calls.Select(c => (bool)c.Options!.AdditionalProperties!["think"]!));

        // Each call was logged with its own tier: the discarded fast call is a cost too.
        // Order is not tested: the rows are written at the same time and SQL Server uniqueidentifier ordering does not follow creation order;
        // the call order was already verified above with host.Model.Calls.
        var logged = await QueryDbAsync(db => db.AiCallLogs.Select(l => l.Tier).ToListAsync(Ct));
        Assert.Equal(["fast", "strong", "strong"], logged.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_fast_answer_without_tools_is_kept_when_the_message_names_no_route_or_company()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();

        host.Model.Says("Nereden ve hangi tarihte gitmek istiyorsunuz?");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), "Ankara'ya bilet bakar mısın");

        Assert.Equal("fast", reply.Routing.Tier);
        Assert.Single(host.Model.Calls);
        Assert.Equal("Nereden ve hangi tarihte gitmek istiyorsunuz?", reply.Answer);
    }

    [Fact]
    public async Task An_empty_model_answer_is_reported_as_such_and_not_as_a_refusal()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var tripId = await FindTripAsync();

        host.Model
            .CallsTool("list_seats", ("trip_id", tripId.ToString()))
            .Says(string.Empty);

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), "Bu seferin boş cam kenarı koltuklarını göster");

        Assert.Equal(AssistantService.EmptyAnswerReply, reply.Answer);
        Assert.Contains(AssistantService.EmptyAnswer, reply.Guardrails);
    }

    [Fact]
    public async Task When_booking_the_model_may_list_the_seats_of_one_trip_only()
    {
        await using var host = new AssistantTestHost(Factory);
        var traveller = await NewTravellerAsync();
        var first = await FindTripAsync();
        var second = await FindTripAsync("bozkir");

        host.Model
            .CallsTool("list_seats", ("trip_id", first.ToString()))
            .CallsTool("list_seats", ("trip_id", second.ToString()))
            .CallsTool("list_seats", ("trip_id", first.ToString()), ("window_only", true))
            .CallsTool("create_reservation_draft", ("trip_id", first.ToString()), ("seat_numbers", new List<object?> { 11 }))
            .Says("11 numara için taslak hazır; onay ve ödeme sizde.");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), BookingRequest);

        // The second trip's list was refused (so the context does not fill up); filtering the same trip again is allowed.
        Assert.Equal([true, false, true, true], reply.ToolCalls.Select(c => c.Succeeded));
        Assert.Equal("Ayırma isteğinde tek sefer sınırı", reply.ToolCalls[1].Summary);
        Assert.Contains("create_reservation_draft", ScriptedChatClient.LastToolResult(host.Model.Calls[2].Messages), StringComparison.Ordinal);
        Assert.Single(reply.Drafts);
    }

    private static string TomorrowIso() =>
        DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3)).AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Makes the fake model call the draft tool and returns the resulting confirmation card.</summary>
    private static async Task<AssistantDraftCardDto> CreateDraftThroughAssistantAsync(AssistantTestHost host, Traveller traveller, Guid tripId, params int[] seatNumbers)
    {
        host.Model
            .CallsTool("create_reservation_draft", ("trip_id", tripId.ToString()), ("seat_numbers", seatNumbers.Cast<object?>().ToList()))
            .Says("Taslak hazır; onay ve ödeme sizde.");

        var reply = await AssistantTestHost.ChatAsync(host.ClientFor(traveller.UserId), BookingRequest);

        return Assert.Single(reply.Drafts);
    }

    private static Task<HttpResponseMessage> PostAssistantConfirmAsync(HttpClient client, Guid draftId, params int[] seatNumbers) =>
        client.PostAsJsonAsync(
            $"/api/assistant/drafts/{draftId}/confirm",
            new
            {
                passengers = seatNumbers.Select(n => new { seatNumber = n, firstName = "Ayşe", lastName = $"Yolcu{n}", gender = "Female" }),
                contactPhone = "+90 555 000 00 00",
            },
            Ct);
}
