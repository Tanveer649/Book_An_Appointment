using Book_An_Appointment1.Helpers;
using Book_An_Appointment1.Localization;
using Book_An_Appointment1.Security;
using Book_An_Appointment1.Models.Appointment;
using Book_An_Appointment1.Services.Interfaces;
using Book_An_Appointment1.ViewModule;
using Book_An_Appointment1.ViewModule.ReviewAndConfirmation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Book_An_Appointment1.Pages.ReviewAndConfimation
{
    public class ReviewAndConfirmationModel : PageModel
    {
        private readonly ILogger<ReviewAndConfirmationModel> _logger;
        private readonly IConfiguration _configuration;
        private readonly IAppointmentBookingService _bookingService;
        private readonly JsonStringLocalizer _localizer;
        private readonly IAppointmentSlipService _slipService;
        private readonly ISlipIndex _slipIndex;
        private readonly ITitleService _titleService;
        private readonly IConsultationService _consultationService;
        public ReviewAndConfirmationViewModel Summary { get; set; } = new();
        public record CreateAppointmentPostRequest(string? PaymentType);

        public ReviewAndConfirmationModel(ILogger<ReviewAndConfirmationModel> logger, IConfiguration configuration,
            IAppointmentBookingService bookingService, JsonStringLocalizer localizer, IAppointmentSlipService slipService, ISlipIndex slipIndex,
            ITitleService titleService, IConsultationService consultationService)
        {
            _titleService = titleService;
            _consultationService = consultationService;
            _localizer = localizer;
            _slipService = slipService;
            _slipIndex = slipIndex;
            _logger = logger;
            _configuration = configuration;
            _bookingService = bookingService;
        }
        public async Task<IActionResult> OnGetAsync()
        {
            _logger.LogInformation("ReviewAndConfirmation OnGet started");

            var sessionData = SessionHelper.GetAppointmentData(HttpContext.Session);

            if (sessionData == null)
            {
                _logger.LogWarning("Session null — redirecting to Page 1");
                return this.GoToStep(BookingStep.Appointment);
            }

            // Charges for THIS patient (consultation + registration fee) → session, used by the page, popup and slip
            await LoadChargesAsync(sessionData);

            // Appointment details
            Summary.HospitalName = sessionData.Hospital ?? "";
            Summary.FacilityId = sessionData.FacilityId ;
            Summary.Specialisation = sessionData.Specialisation ?? "";
            Summary.SpecialisationId = sessionData.SpecialityId;
            Summary.DoctorName = sessionData.DoctorName ?? "";
            Summary.DoctorId = sessionData.DoctorId;
            Summary.SlotDisplayText = sessionData.SlotDisplayText ?? "";
            Summary.SlotDate = sessionData.SlotDate ?? "";
            Summary.SlotTime = sessionData.SlotTime ?? "";
            Summary.ConsultationFee = sessionData.ConsultationFee;
            Summary.RegistrationFee = sessionData.RegistrationFee;
            Summary.PatientType = sessionData.PatientType;

            if (sessionData.PatientType == "registered")
            {

                Summary.FirstName = sessionData.RegisteredPatient.FirstName;
                Summary.MiddleName = sessionData.RegisteredPatient.MiddleName;
                Summary.LastName = sessionData.RegisteredPatient.LastName;
                Summary.Mobile = sessionData.RegisteredPatient.Mobile;
                Summary.Gender = sessionData.RegisteredPatient.Gender;
                Summary.DOB = sessionData.RegisteredPatient.DOB;
                Summary.Title = sessionData.RegisteredPatient.TitleName ?? "";
                Summary.TitleId= sessionData.RegisteredPatient.TitleId;
                Summary.RegistrationNo = sessionData.RegisteredPatient.RegistrationNo;
            }

            else
            {

                Summary.Title = sessionData.NewPatient.TitleName ?? "";
                Summary.TitleId = sessionData.NewPatient.TitleId;
                Summary.FirstName = sessionData.NewPatient.FirstName ?? "";
                Summary.MiddleName = sessionData.NewPatient.MiddleName ?? "";
                Summary.LastName = sessionData.NewPatient.LastName ?? "";
                Summary.Gender = sessionData.NewPatient.Gender ?? "";
                Summary.DOB = sessionData.NewPatient.DOB ?? "";
                Summary.Mobile = sessionData.NewPatient.Mobile ?? "";
                Summary.CountryCode = sessionData.NewPatient.CountryCode ?? "+91";
                Summary.Email = sessionData.NewPatient.Email ?? "";
                Summary.BloodGroup = sessionData.NewPatient.BloodGroup ?? "";
                Summary.Address = sessionData.NewPatient.Address ?? "";
                Summary.CountryId = sessionData.NewPatient.CountryId;
                Summary.StateId = sessionData.NewPatient.StateId;
                Summary.CityId = sessionData.NewPatient.CityId;
                Summary.Pincode = sessionData.NewPatient.Pincode ?? "";

            }

            // Notes + Consent
            Summary.AppointmentNotes = sessionData.AppointmentNotes ?? "";
            Summary.ConsentTerms = sessionData.ConsentAccepted;
            Summary.ConsentMarketing = sessionData.ConsentMarketing;


            Summary.EnablePayNow = _configuration.GetValue<bool>("PaymentSettings:EnablePayNow", true);
            Summary.EnablePayOnArrival = _configuration.GetValue<bool>("PaymentSettings:EnablePayOnArrival", true);

            _logger.LogInformation(
                "ReviewAndConfirmation loaded | Patient={Name} Doctor={Doctor}",
                $"{Summary.FirstName} {Summary.LastName}",
                Summary.DoctorName);

            return Page();
        }

        // Edit / Back buttons (anti-forgery checked) — the only way to an earlier step; typing URLs cannot do it
        public IActionResult OnPostBack(string? to) =>
            this.GoToStep(to == "appointment" ? BookingStep.Appointment : BookingStep.PatientDetails);

        // ── AJAX: Create Appointment (Pay on arrival / Pay now) ──
        public async Task<JsonResult> OnPostCreateAppointmentAsync([FromBody] CreateAppointmentPostRequest request)
        {
            var paymentType = request?.PaymentType?.Trim().ToLowerInvariant();
            _logger.LogInformation("OnPostCreateAppointmentAsync | PaymentType={P}", paymentType);

            var sessionData = SessionHelper.GetAppointmentData(HttpContext.Session);
            if (sessionData == null || sessionData.DoctorId <= 0 || string.IsNullOrEmpty(sessionData.SlotTime))
            {
                _logger.LogWarning("CreateAppointment — session expired");
                return new JsonResult(new
                {
                    success = false,
                    message = _localizer.Text("Errors.SessionExpired"),
                    redirectUrl = Url.Content("~" + BookingFlow.BasePath)
                });
            }

            var isPayNow = paymentType == "now";
            var isPayOnArrival = paymentType == "arrival";

            // ── Payment option allowed as per config ──────
            if ((!isPayNow && !isPayOnArrival) ||
                (isPayNow && !_configuration.GetValue<bool>("PaymentSettings:EnablePayNow", true)) ||
                (isPayOnArrival && !_configuration.GetValue<bool>("PaymentSettings:EnablePayOnArrival", true)))
            {
                _logger.LogWarning("CreateAppointment — payment option not allowed | PaymentType={P}", paymentType);
                return new JsonResult(new { success = false, message = _localizer.Text("Errors.PaymentOptionUnavailable") });
            }

            // Check gateway url before booking, otherwise appointment is created but user cannot pay
            var gatewayUrl = _configuration["PaymentSettings:PaymentGatewayUrl"]?.Trim();
            if (isPayNow && !Uri.IsWellFormedUriString(gatewayUrl, UriKind.Absolute))
            {
                _logger.LogError("CreateAppointment — PaymentSettings:PaymentGatewayUrl missing or invalid");
                return new JsonResult(new { success = false, message = _localizer.Text("Errors.OnlinePaymentUnavailable") });
            }

            try
            {
                var apiRequest = BuildCreateAppointmentRequest(sessionData, isPayNow);

                // Registered patient without a title in the HIS → titleId 0, which the HIS rejects
                // (FOREIGN KEY fk_DoctorAppointment_TitleId → TitleMaster). Work it out from the title master first.
                await EnsureTitleIdAsync(sessionData, apiRequest);

                // ── Server Side Validation (before API call) ──
                var errors = ValidateBookingRequest(sessionData, apiRequest);
                if (errors.Count > 0)
                {
                    _logger.LogWarning("CreateAppointment validation failed | Errors={E}", string.Join(" | ", errors));
                    return new JsonResult(new { success = false, message = errors[0] });
                }

                var result = await _bookingService.CreateAppointmentAsync(apiRequest);

                var appointmentId = result?.Data?.AppointmentId?.Trim() ?? "";

                if (!string.Equals(result?.Status, "success", StringComparison.OrdinalIgnoreCase) ||
                    !long.TryParse(appointmentId, out var id) || id <= 0)
                {
                    _logger.LogWarning("CreateAppointment API failed | Message={M} ErrorCode={E} TitleId={T} PatientType={PT}",
                        result?.Message, result?.ErrorCode, apiRequest.TitleId, sessionData.PatientType);
                    return new JsonResult(new
                    {
                        success = false,
                        message = PatientSafeMessage(result?.Message) ?? _localizer.Text("Errors.BookingFailed")
                    });
                }

                _logger.LogInformation("Appointment created | AppointmentId={A} PaymentType={P}", appointmentId, paymentType);

                // Session data is cleared below, so build the popup fallback first
                var booked = BuildBookedDetailsFromSession(sessionData, appointmentId);

                SessionHelper.ClearAppointmentData(HttpContext.Session);

                if (isPayNow)
                {
                    return new JsonResult(new
                    {
                        success = true,
                        redirectUrl = QueryHelpers.AddQueryString(gatewayUrl!, "var", appointmentId)
                    });
                }

                await ApplyAppointmentDetailsAsync(booked);
                AttachSlip(booked);

                return new JsonResult(new { success = true, appointment = booked });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "OnPostCreateAppointmentAsync failed | PaymentType={P}", paymentType);
                return new JsonResult(new { success = false, message = _localizer.Text("Errors.BookingFailed") });
            }
        }

        // ── Private Builders ─────────────────────────────────
        private CreateAppointmentRequest BuildCreateAppointmentRequest(AppointmentSessionData s, bool isPayNow)
        {
            var slotMinutes = _configuration.GetValue<int>("AppointmentApi:DefaultSlotMinutes", 15);
            var from = ParseDate(s.SlotTime);
            var to = ParseDate(HttpContext.Session.GetString("Booking.SlotEnd")) ?? from?.AddMinutes(slotMinutes);

            var request = new CreateAppointmentRequest
            {
                FacilityCode = s.FacilityId.ToString(),
                DoctorId = s.DoctorId.ToString(),
                AppFromDateTime = from?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? s.SlotTime,
                AppToDateTime = to?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "",
                Remarks = s.AppointmentNotes?.Trim() ?? "",
                Source = _configuration["AppointmentApi:Source"] ?? "",
                AppointmentType = _configuration["AppointmentApi:AppointmentType"] ?? "",
                SourceAppointmentId = _configuration["AppointmentApi:SourceAppointmentId"] ?? "",
                IsOnlinePayment = isPayNow
            };

            if (s.PatientType == "registered")
            {
                var p = s.RegisteredPatient;
                request.RegistrationNo = long.TryParse(p.RegistrationNo, out var regNo) ? regNo : 0;
                request.GuestPatientId = string.IsNullOrWhiteSpace(p.GuestPatientId) ? "0" : p.GuestPatientId;
                request.TitleId = p.TitleId.ToString();
                request.FirstName = p.FirstName?.Trim() ?? "";
                request.MiddleName = p.MiddleName?.Trim() ?? "";
                request.LastName = p.LastName?.Trim() ?? "";
                request.Dob = FormatDob(p.DOB);
                request.Gender = GetGenderCode(p.Gender);
                request.MobileNo = p.Mobile?.Trim() ?? "";
            }
            else
            {
                var p = s.NewPatient;
                request.RegistrationNo = 0;
                request.GuestPatientId = "0";
                request.TitleId = p.TitleId.ToString();
                request.FirstName = p.FirstName?.Trim() ?? "";
                request.MiddleName = p.MiddleName?.Trim() ?? "";
                request.LastName = p.LastName?.Trim() ?? "";
                request.Dob = FormatDob(p.DOB);
                request.Gender = GetGenderCode(p.Gender);
                request.MobileNo = p.Mobile?.Trim() ?? "";
                request.Address1 = p.Address?.Trim() ?? "";
                request.CityCode = p.CityId > 0 ? p.CityId.ToString() : "";
                request.StateCode = p.StateId > 0 ? p.StateId.ToString() : "";
                request.CountryCode = p.CountryId > 0 ? p.CountryId.ToString() : "";
                request.PinCode = p.Pincode?.Trim() ?? "";
            }

            return request;
        }

        // ── Charges (GetConsultationCharges for the chosen patient) ──
        // Registered patient: UHID + GuestPateintId from VerifyPatientOTP (UHID 0 = account without registration).
        // New patient: 0 / 0. The HIS returns the lines that apply, e.g.
        //   CL "CONSULTATION CHARGES" (netAmount) + O "REGISTRATION FEE" (netAmount, only when registration is due).
        // Consultation = the "CL" line; registration = every line whose name contains "REGISTRATION".
        // API down / no CL line → consultation stays the doctor fee from page 1, registration 0 (logged).
        private async Task LoadChargesAsync(AppointmentSessionData s)
        {
            var registered = s.PatientType == "registered";
            var regNo = registered ? s.RegisteredPatient.RegistrationNo : "0";
            var guestId = registered ? s.RegisteredPatient.GuestPatientId : "0";

            // Fallback when the HIS sends no consultation line: the doctor fee shown on pages 1-2
            if (s.DoctorFee > 0) s.ConsultationFee = s.DoctorFee;

            try
            {
                var lines = await _consultationService.GetPatientChargesAsync(s.FacilityId, s.DoctorId, regNo, guestId);
                if (lines == null || lines.Count == 0)
                {
                    _logger.LogWarning("GetConsultationCharges returned nothing | DoctorId={D} PatientType={P} — using the doctor fee", s.DoctorId, s.PatientType);
                    s.RegistrationFee = 0;
                }
                else
                {
                    static decimal Net(Book_An_Appointment1.Models.Consultation.ConsultationItem x) =>
                        decimal.TryParse(string.IsNullOrWhiteSpace(x.NetAmount) ? x.Price : x.NetAmount,
                            NumberStyles.Any, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : 0;

                    var consultation = lines.FirstOrDefault(x => string.Equals(x.ServiceType?.Trim(), "CL", StringComparison.OrdinalIgnoreCase));
                    if (consultation != null) s.ConsultationFee = Net(consultation);

                    s.RegistrationFee = lines
                        .Where(x => !string.Equals(x.ServiceType?.Trim(), "CL", StringComparison.OrdinalIgnoreCase) &&
                                    (x.ServiceName ?? "").Contains("REGISTRATION", StringComparison.OrdinalIgnoreCase))
                        .Sum(Net);

                    _logger.LogInformation("Charges | DoctorId={D} PatientType={P} HasGuestId={G} Consultation={C} Registration={R}",
                        s.DoctorId, s.PatientType, guestId != "0" && !string.IsNullOrWhiteSpace(guestId), s.ConsultationFee, s.RegistrationFee);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "GetConsultationCharges failed | DoctorId={D} — using the doctor fee, no registration fee", s.DoctorId);
                s.RegistrationFee = 0;
            }

            SessionHelper.SetAppointmentData(HttpContext.Session, s);
        }

        // ── Title (registered patients) ────────────────────
        // The HIS may hold a patient without a title → titleId "0", which CreateAppointment rejects
        // (TitleMaster foreign key). Work it out from the HIS title master (GetTitles, cached 24 h):
        //   1. the title name the HIS sent with the patient (e.g. "Mrs.")
        //   2. gender + age: male → "Mr." (under 18: "Master"), female → "Ms." (under 18: "Baby"),
        //      falling back to any title of that gender ("M" / "F") in the master
        // Nothing found (or the title list cannot be read) → titleId stays 0 and ValidateBookingRequest stops it.
        private async Task EnsureTitleIdAsync(AppointmentSessionData s, CreateAppointmentRequest r)
        {
            if (int.TryParse(r.TitleId, out var current) && current > 0) return;

            List<Book_An_Appointment1.Models.PatientTitle.TitleItem>? titles = null;
            try { titles = (await _titleService.GetTitlesAsync())?.TitleList; }
            catch (Exception ex) { _logger.LogWarning(ex, "Title list unavailable — titleId cannot be worked out"); }
            if (titles == null || titles.Count == 0) return;

            static string Norm(string? x) => (x ?? "").Trim().TrimEnd('.').ToUpperInvariant();
            Book_An_Appointment1.Models.PatientTitle.TitleItem? ByName(params string[] names) =>
                titles.FirstOrDefault(t => t.TitleId > 0 && names.Any(n => Norm(t.Name) == Norm(n)));

            var name = s.PatientType == "registered" ? s.RegisteredPatient.TitleName : s.NewPatient.TitleName;
            var title = string.IsNullOrWhiteSpace(name) ? null : ByName(name);
            var how = "title name";

            if (title == null)
            {
                var gender = (s.PatientType == "registered" ? s.RegisteredPatient.Gender : s.NewPatient.Gender)?.Trim() ?? "";
                var dob = ParseDate(r.Dob);
                var child = dob != null && dob.Value.AddYears(18) > DateTime.Today;
                var g = gender.StartsWith("M", StringComparison.OrdinalIgnoreCase) ? "M"
                      : gender.StartsWith("F", StringComparison.OrdinalIgnoreCase) ? "F" : "";

                title = g switch
                {
                    "M" => (child ? ByName("Master") : null) ?? ByName("Mr") ?? titles.FirstOrDefault(t => t.TitleId > 0 && Norm(t.Gender) == "M"),
                    "F" => (child ? ByName("Baby") : null) ?? ByName("Ms", "Mrs") ?? titles.FirstOrDefault(t => t.TitleId > 0 && Norm(t.Gender) == "F"),
                    _ => null
                };
                how = "gender";
            }

            if (title != null)
            {
                r.TitleId = title.TitleId.ToString(CultureInfo.InvariantCulture);
                _logger.LogInformation("CreateAppointment — patient had no titleId, using TitleId={T} (from {How})", title.TitleId, how);
            }
            else
            {
                _logger.LogWarning("CreateAppointment — patient has no titleId and none could be worked out | PatientType={P}", s.PatientType);
            }
        }

        // Text from a failed CreateAppointment that may be shown to the patient. Database / technical errors
        // (SQL statements, constraints, exceptions) are logged but never shown — they confuse patients and
        // reveal internals. null → the caller shows the generic "booking failed" message.
        private static string? PatientSafeMessage(string? apiMessage)
        {
            var m = apiMessage?.Trim();
            if (string.IsNullOrEmpty(m)) return null;
            return Regex.IsMatch(m, @"\b(INSERT|UPDATE|DELETE|SELECT)\b|constraint|FOREIGN KEY|PRIMARY KEY|database|dbo\.|SQL|exception|stack ?trace|null reference|object reference|timeout expired",
                RegexOptions.IgnoreCase) ? null : m;
        }

        // ── Validation Helpers ─────────────────────────────
        private List<string> ValidateBookingRequest(AppointmentSessionData s, CreateAppointmentRequest r)
        {
            var errors = new List<string>();
            var isRegistered = s.PatientType == "registered";

            // Config — wrong setup should never reach the API
            if (string.IsNullOrWhiteSpace(r.Source) || string.IsNullOrWhiteSpace(r.AppointmentType))
            {
                _logger.LogError("AppointmentApi:Source / AppointmentType missing in appsettings");
                errors.Add(_localizer.Text("Errors.BookingUnavailable"));
                return errors;
            }

            // Appointment
            if (s.FacilityId <= 0 || s.DoctorId <= 0)
                errors.Add(_localizer.Text("Errors.SelectDoctorAgain"));

            var from = ParseDate(r.AppFromDateTime);
            var to = ParseDate(r.AppToDateTime);
            if (from == null || to == null || to <= from)
                errors.Add(_localizer.Text("Errors.InvalidSlot"));
            else if (from <= DateTime.Now)
                errors.Add(_localizer.Text("Errors.SlotPassed"));

            // Patient
            if (isRegistered ? !s.RegisteredPatient.IsMobileVerified : !s.NewPatient.IsMobileVerified)
                errors.Add(_localizer.Text("Validation.VerifyMobile"));

            if (!Regex.IsMatch(r.MobileNo, @"^\d{10}$"))
                errors.Add(_localizer.Text("Validation.MobileInvalid"));

            // A family member must be selected; UHID may be 0 (account created, no appointment booked yet) —
            // CreateAppointment then gets registrationNo 0 + the patient's own details, as for unregistered patients
            if (isRegistered && (s.RegisteredPatient.SelectedIndex < 0 ||
                                 s.RegisteredPatient.SelectedIndex >= s.RegisteredPatient.PatientList.Count))
                errors.Add(_localizer.Text("Errors.RegisteredNotFound"));

            // Registered patient whose title could not be worked out (EnsureTitleIdAsync) — the HIS would reject it
            if (isRegistered && (!int.TryParse(r.TitleId, out var regTitle) || regTitle <= 0))
                errors.Add(_localizer.Text("Errors.PatientTitleMissing"));

            if (!isRegistered)
            {
                if (r.TitleId == "0" || string.IsNullOrWhiteSpace(r.TitleId))
                    errors.Add(_localizer.Text("Validation.SelectTitle"));
                if (string.IsNullOrWhiteSpace(r.LastName))
                    errors.Add(_localizer.Text("Validation.LastNameRequired"));
            }

            if (string.IsNullOrWhiteSpace(r.FirstName))
                errors.Add(_localizer.Text("Validation.FirstNameRequired"));

            var dob = ParseDate(r.Dob);
            if (dob == null)
                errors.Add(_localizer.Text("Validation.DobRequired"));
            else if (dob >= DateTime.Today)
                errors.Add(_localizer.Text("Validation.DobPast"));

            if (string.IsNullOrWhiteSpace(r.Gender))
                errors.Add(_localizer.Text("Validation.SelectGender"));

            if (!s.ConsentAccepted)
                errors.Add(_localizer.Text("Validation.AcceptTerms"));

            return errors;
        }

        private BookedAppointmentViewModel BuildBookedDetailsFromSession(AppointmentSessionData s, string appointmentId)
        {
            var isRegistered = s.PatientType == "registered";
            var slot = ParseDate(s.SlotTime);
            // whole rupees, as shown on Review. Registration fee = what GetConsultationCharges returned for this
            // patient (0 when not due) — for registered patients too (UHID 0 = account without registration)
            var total = Fee.Total(s.ConsultationFee, s.RegistrationFee);

            return new BookedAppointmentViewModel
            {
                AppointmentId = appointmentId,
                PatientName = CleanSpaces(isRegistered
                    ? $"{s.RegisteredPatient.TitleName} {s.RegisteredPatient.FirstName} {s.RegisteredPatient.MiddleName} {s.RegisteredPatient.LastName}"
                    : $"{s.NewPatient.TitleName} {s.NewPatient.FirstName} {s.NewPatient.MiddleName} {s.NewPatient.LastName}"),
                RegistrationNo = isRegistered ? s.RegisteredPatient.RegistrationNo : null,
                Mobile = isRegistered ? s.RegisteredPatient.Mobile : s.NewPatient.Mobile,
                DoctorName = s.DoctorName,
                Specialisation = s.Specialisation,
                HospitalName = s.Hospital,
                AppointmentDate = slot?.ToString("dd MMM yyyy") ?? s.SlotDate,
                AppointmentDay = slot?.ToString("dddd") ?? "",
                AppointmentTime = slot?.ToString("hh:mm tt") ?? s.SlotTime,
                AmountPayable = "₹ " + Money(total),
                PaymentMode = _localizer.Text("Review.PayAtHospital"),
                StartsAt = slot,
                EndsAt = ParseDate(HttpContext.Session.GetString("Booking.SlotEnd"))
            };
        }

        // Slip link + QR + PDF / print / calendar links for the booked popup. Never fails the booking.
        private void AttachSlip(BookedAppointmentViewModel booked)
        {
            try
            {
                var token = _slipService.CreateToken(new SlipTicket(booked.AppointmentId, booked.AmountPayable, booked.Mobile,
                    booked.PaymentMode, booked.RegistrationNo ?? "", booked.PatientName));
                var slipUrl = _slipService.SlipUrl(Request, token);

                // Optional buttons — appsettings SlipSettings:EnableViewSlip / EnableAddToCalendar
                var viewSlip = _configuration.GetValue("SlipSettings:EnableViewSlip", false);
                var calendar = _configuration.GetValue("SlipSettings:EnableAddToCalendar", false) && booked.StartsAt != null;

                booked.SlipUrl = slipUrl;
                booked.ViewSlipUrl = viewSlip ? slipUrl : null;
                booked.PdfUrl = slipUrl + "?handler=Pdf";
                booked.PrintUrl = _configuration.GetValue("SlipSettings:EnablePrint", false) ? slipUrl + "?print=1" : null;
                booked.IcsUrl = calendar ? slipUrl + "?handler=Ics" : null;
                booked.QrSvg = _slipService.QrSvg(slipUrl);

                // "Find my slip" (appsettings FindSlipSettings:Enabled): remember this slip for the patient's mobile
                if (_configuration.GetValue("FindSlipSettings:Enabled", false))   // save the slip detail in app_data folder which used to find the sleep detail.
                    _slipIndex.Save(booked.Mobile, new SlipRecord
                    {
                        AppointmentId = booked.AppointmentId,
                        MaskedMobile = booked.Mobile,
                        Amount = booked.AmountPayable,
                        PaymentMode = booked.PaymentMode,
                        Uhid = booked.RegistrationNo ?? "",
                        PatientName = booked.PatientName,
                        DoctorName = booked.DoctorName,
                        Specialisation = booked.Specialisation,
                        StartsAt = booked.StartsAt
                    });
                if (calendar) booked.GoogleCalendarUrl = _slipService.GoogleCalendarUrl(new AppointmentSlip
                {
                    AppointmentId = booked.AppointmentId,
                    PatientName = booked.PatientName,
                    DoctorName = booked.DoctorName,
                    Specialisation = booked.Specialisation,
                    HospitalName = booked.HospitalName,
                    StartsAt = booked.StartsAt,
                    EndsAt = booked.EndsAt
                }, slipUrl);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Appointment slip could not be prepared | AppointmentId={A}", booked.AppointmentId);
            }
        }

        // Booked details from GetAppointmentByID; on any failure keep the session values
        // because the appointment itself is already created
        private async Task ApplyAppointmentDetailsAsync(BookedAppointmentViewModel booked)
        {
            try
            {
                var result = await _bookingService.GetAppointmentByIdAsync(booked.AppointmentId);
                var item = result?.Data?.FirstOrDefault();

                if (!string.Equals(result?.Status, "success", StringComparison.OrdinalIgnoreCase) || item == null)
                {
                    _logger.LogWarning("GetAppointmentByID no record | AppointmentId={A} Message={M}",
                        booked.AppointmentId, result?.Message);
                    return;
                }

                var start = ParseDate(item.AppStartTime);

                booked.PatientName = Prefer(item.PatientName, booked.PatientName);
                booked.RegistrationNo = Prefer(item.RegistrationNo, booked.RegistrationNo ?? "");
                booked.DoctorName = Prefer(item.DoctorName, booked.DoctorName);
                booked.Specialisation = Prefer(item.SpecializationName, booked.Specialisation);
                booked.HospitalName = Prefer(item.FacilityName, booked.HospitalName);
                booked.AppointmentDate = start?.ToString("dd MMM yyyy") ?? booked.AppointmentDate;
                booked.AppointmentDay = start?.ToString("dddd") ?? booked.AppointmentDay;
                booked.AppointmentTime = start?.ToString("hh:mm tt") ?? booked.AppointmentTime;
                booked.StartsAt = start ?? booked.StartsAt;
                booked.EndsAt = ParseDate(item.AppToTime) ?? booked.EndsAt;
                booked.VisitType = item.VisitType;
                booked.Status = item.Status;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "GetAppointmentByID failed | AppointmentId={A}", booked.AppointmentId);
            }
        }

        // ── Helpers ──────────────────────────────────────────
        // Match "Male" / "M" against AppointmentApi:GenderCodes keys
        private string GetGenderCode(string? gender) => GenderCode.Resolve(_configuration, gender, _logger);

        private static DateTime? ParseDate(string? value) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        private static string FormatDob(string? dob) =>
            ParseDate(dob)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? dob ?? "";

        private static string Prefer(string? apiValue, string fallback) =>
            CleanSpaces(string.IsNullOrWhiteSpace(apiValue) ? fallback : apiValue);

        private static string CleanSpaces(string value) =>
            string.Join(" ", value.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        private static string Money(decimal v) => Fee.Text(v);   // whole rupees (Helpers/Fee.cs)
    }
}
