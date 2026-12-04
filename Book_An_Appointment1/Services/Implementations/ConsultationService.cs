using Book_An_Appointment1.API.Clients;
using Book_An_Appointment1.API.EndPoints;
using Book_An_Appointment1.Models.Common;
using Book_An_Appointment1.Models.Consultation;
using Book_An_Appointment1.Services.Interfaces;
using BookAppointmentPortal.Api.Clients;

namespace Book_An_Appointment1.Services.Implementations
{
    public class ConsultationService : BaseApiClient, IConsultationService
    {
        public ConsultationService(
            IHttpClientFactory clientFactory,
            ILogger<ConsultationService> logger,
            ApiUrlBuilder apiUrlBuilder)
            : base(clientFactory, logger, apiUrlBuilder)
        {
        }

        public async Task<List<ConsultationItem>?> GetConsultationFeeAsync(
            int facilityId,
            int doctorId)
        {

            var url = ApiUrlBuilder.BuildUrl(ApiRoutes.GetConsultationCharges, "GetConsultationParams",
                new Dictionary<string, string> 
                {
                    { "facilityCode", facilityId.ToString() },
                    { "doctorId", doctorId.ToString() }
                });

            var response = await GetAsync<ApiResponse<List<ConsultationItem>>>(url);

            return response?.Data;
        }

        // Charges for one patient (Review page): consultation ("CL") + registration fee, as the HIS decides for
        // this patient. registered patient = UHID (registrationNo) + GuestPateintId from VerifyPatientOTP; new patient = 0 / 0.
        // The HIS spells the parameter "GuestPateintId" — the correct spelling returns 404 (checked against the live API).
        public async Task<List<ConsultationItem>?> GetPatientChargesAsync(
            int facilityId, int doctorId, string? registrationNo, string? guestPatientId)
        {
            static string IdOrZero(string? v) => long.TryParse(v?.Trim(), out var n) && n > 0 ? n.ToString() : "0";

            var url = ApiUrlBuilder.BuildUrl(ApiRoutes.GetConsultationCharges, "GetConsultationParams",
                new Dictionary<string, string>
                {
                    { "facilityCode", facilityId.ToString() },
                    { "doctorId", doctorId.ToString() },
                    { "registrationNo", IdOrZero(registrationNo) },
                    { "GuestPateintId", IdOrZero(guestPatientId) }
                });

            var response = await GetAsync<ApiResponse<List<ConsultationItem>>>(url);
            return response?.Data;
        }
    }
}