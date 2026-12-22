using Rota.Domain.Entities;

namespace Rota.Tests.Orchestration;

/// <summary>
/// Randevu gecikmesi hesabı ve sorumluluk kaydı. Bu değerler ceza müzakeresinin dayanağı
/// olduğu için tolerans ve sınır davranışı sabitleniyor.
/// </summary>
[TestFixture]
public sealed class DelayTests
{
    private static readonly DateTime Nine = new(2026, 8, 7, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Twelve = new(2026, 8, 7, 12, 0, 0, DateTimeKind.Utc);

    private static Waypoint NewWaypoint() =>
        Waypoint.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), 1);

    // ── Randevu penceresi ───────────────────────────────────────────────────────

    [Test]
    public void Window_appointment_is_late_after_the_end_plus_tolerance()
    {
        var waypoint = NewWaypoint();
        waypoint.SetAppointment(AppointmentType.Window, Nine, Twelve, flexMinutes: 15);

        Assert.Multiple(() =>
        {
            waypoint.MarkArrived(Twelve.AddMinutes(10));
            Assert.That(waypoint.LateMinutes(), Is.Null, "tolerans içinde gecikme sayılmaz");
        });

        var late = NewWaypoint();
        late.SetAppointment(AppointmentType.Window, Nine, Twelve, flexMinutes: 15);
        late.MarkArrived(Twelve.AddMinutes(45));

        // 12:00 + 15 dk tolerans = 12:15; 12:45 varış → 30 dakika gecikme.
        Assert.That(late.LateMinutes(), Is.EqualTo(30));
    }

    [Test]
    public void Exact_appointment_measures_from_the_stated_time()
    {
        var waypoint = NewWaypoint();
        waypoint.SetAppointment(AppointmentType.Exact, Nine, null, flexMinutes: 10);
        waypoint.MarkArrived(Nine.AddMinutes(25));

        // 09:00 + 10 dk = 09:10; 09:25 varış → 15 dakika.
        Assert.That(waypoint.LateMinutes(), Is.EqualTo(15));
    }

    [Test]
    public void No_appointment_means_no_delay_concept()
    {
        var none = NewWaypoint();
        none.SetAppointment(AppointmentType.None, Nine, Twelve);
        none.MarkArrived(Twelve.AddHours(5));

        var queue = NewWaypoint();
        queue.SetAppointment(AppointmentType.FirstComeFirstServed, Nine, Twelve);
        queue.MarkArrived(Twelve.AddHours(5));

        // Sıra bekleme randevusunda beklemek normaldir; gecikme cezası doğmaz.
        Assert.Multiple(() =>
        {
            Assert.That(none.LateMinutes(), Is.Null);
            Assert.That(queue.LateMinutes(), Is.Null);
            Assert.That(queue.AppointmentDeadline(), Is.Null);
        });
    }

    [Test]
    public void Delay_needs_an_actual_arrival()
    {
        var waypoint = NewWaypoint();
        waypoint.SetAppointment(AppointmentType.Window, Nine, Twelve);

        // Araç henüz varmadıysa "geç kaldı" denemez — sadece henüz gelmemiştir.
        Assert.That(waypoint.LateMinutes(), Is.Null);
    }

    [Test]
    public void Early_arrival_is_detected_separately()
    {
        var waypoint = NewWaypoint();
        waypoint.SetAppointment(AppointmentType.Window, Nine, Twelve, flexMinutes: 15);
        waypoint.MarkArrived(Nine.AddMinutes(-30));

        // Bazı rampalar erken aracı da kabul etmez; erken varış gecikme değildir ama işaretlenir.
        Assert.Multiple(() =>
        {
            Assert.That(waypoint.IsEarly(), Is.True);
            Assert.That(waypoint.LateMinutes(), Is.Null);
        });
    }

    [Test]
    public void Partial_minute_rounds_up()
    {
        var waypoint = NewWaypoint();
        waypoint.SetAppointment(AppointmentType.Exact, Nine, null);
        waypoint.MarkArrived(Nine.AddSeconds(30));

        // Yarım dakika gecikme 1 dakika sayılır — lehte yuvarlama tartışma yaratır.
        Assert.That(waypoint.LateMinutes(), Is.EqualTo(1));
    }

    // ── Sorumluluk ──────────────────────────────────────────────────────────────

    [Test]
    public void Fault_defaults_follow_the_reason_code()
    {
        Assert.Multiple(() =>
        {
            Assert.That(WaypointDelay.DefaultFaultFor(DelayReason.VehicleBreakdown),
                Is.EqualTo(DelayFaultParty.Carrier));
            Assert.That(WaypointDelay.DefaultFaultFor(DelayReason.LoadingDelay),
                Is.EqualTo(DelayFaultParty.Shipper));
            Assert.That(WaypointDelay.DefaultFaultFor(DelayReason.UnloadingDelay),
                Is.EqualTo(DelayFaultParty.Consignee));
            Assert.That(WaypointDelay.DefaultFaultFor(DelayReason.Weather),
                Is.EqualTo(DelayFaultParty.ForceMajeure));
            Assert.That(WaypointDelay.DefaultFaultFor(DelayReason.Unknown),
                Is.EqualTo(DelayFaultParty.Undetermined));
        });
    }

    [Test]
    public void New_delay_starts_unconfirmed()
    {
        var delay = WaypointDelay.Create(
            Guid.CreateVersion7(), Twelve, Twelve.AddMinutes(45), 45, Twelve);

        // Sistem önerisi kesinleşmiş sayılmaz — para konuşulan kararı operatör onaylar.
        Assert.Multiple(() =>
        {
            Assert.That(delay.IsFaultConfirmed, Is.False);
            Assert.That(delay.FaultParty, Is.EqualTo(DelayFaultParty.Undetermined));
        });
    }

    [Test]
    public void Changing_reason_updates_the_suggested_fault()
    {
        var delay = WaypointDelay.Create(
            Guid.CreateVersion7(), Twelve, Twelve.AddMinutes(45), 45, Twelve);

        delay.AssignFault(faultParty: null, reason: DelayReason.UnloadingDelay);

        Assert.Multiple(() =>
        {
            Assert.That(delay.FaultParty, Is.EqualTo(DelayFaultParty.Consignee));
            Assert.That(delay.IsFaultConfirmed, Is.True);
        });
    }

    [Test]
    public void Explicit_fault_overrides_the_reason_default()
    {
        var delay = WaypointDelay.Create(
            Guid.CreateVersion7(), Twelve, Twelve.AddMinutes(45), 45, Twelve);

        // Trafik varsayılanı taşıyıcıdır ama operatör mücbir sebep diyebilir —
        // sel nedeniyle yol kapandıysa bu karar doğrudur.
        delay.AssignFault(DelayFaultParty.ForceMajeure, DelayReason.Traffic, "Sel, D100 kapalı");

        Assert.Multiple(() =>
        {
            Assert.That(delay.FaultParty, Is.EqualTo(DelayFaultParty.ForceMajeure));
            Assert.That(delay.Reason, Is.EqualTo(DelayReason.Traffic));
            Assert.That(delay.Description, Is.EqualTo("Sel, D100 kapalı"));
        });
    }

    [Test]
    public void Negative_delay_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            WaypointDelay.Create(Guid.CreateVersion7(), Twelve, Twelve.AddMinutes(-10), -10, Twelve));
    }

    [Test]
    public void Timing_can_be_recalculated()
    {
        var delay = WaypointDelay.Create(
            Guid.CreateVersion7(), Twelve, Twelve.AddMinutes(45), 45, Twelve);

        // Varış damgası düzeltildi: süre güncellenir, sorumluluk kararı korunur.
        delay.AssignFault(DelayFaultParty.Shipper);
        delay.UpdateTiming(Twelve, Twelve.AddMinutes(20), 20);

        Assert.Multiple(() =>
        {
            Assert.That(delay.MinutesLate, Is.EqualTo(20));
            Assert.That(delay.FaultParty, Is.EqualTo(DelayFaultParty.Shipper));
            Assert.That(delay.IsFaultConfirmed, Is.True);
        });
    }
}
