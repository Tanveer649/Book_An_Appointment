using Book_An_Appointment1.Models.Consultation;

namespace Book_An_Appointment1.Services.Interfaces
{
    //public interface IConsultationService
    //{
    //    Task<List<ConsultationResponse>?> GetConsultationFeeAsync(
    //        int facilityId,
    //        int doctorId);
    //}
    public interface IConsultationService
    {
        Task<List<ConsultationItem>?> GetConsultationFeeAsync(
            int facilityId,
            int doctorId);

        // Review page: charges for the chosen patient (registrationNo / GuestPateintId; "0" for a new patient)
        Task<List<ConsultationItem>?> GetPatientChargesAsync(
            int facilityId, int doctorId, string? registrationNo, string? guestPatientId);
    }
}
