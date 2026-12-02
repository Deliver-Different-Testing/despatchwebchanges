namespace DespatchWeb.EntityClasses
{
    public partial class DD_fncJob_StopChargeBasisResult
    {
        public decimal? ExtraStop { get; set; }
        public decimal? ExtraStopDP { get; set; }
        public bool? ApplyExtraStopFuel { get; set; }
        public bool? ApplyExtraStopCourierFuel { get; set; }
        public bool? UseStopMileage { get; set; }
        public bool? HasSet { get; set; }
        public int? RateID { get; set; }
        public bool? IsDistanceRate { get; set; }
        public decimal? PerDistanceRate { get; set; }
        public decimal? DriverPerDistanceRate { get; set; }
        public bool? UseDistanceFuel { get; set; }
        public bool? UseCourierDistanceFuel { get; set; }
        public int? ExtraChargeID { get; set; }
        public int? FuelSurchargeID { get; set; }
        public decimal? CourierFuelPercentage { get; set; }
        public decimal? Mfv { get; set; }
        public decimal? Ppd { get; set; }
    }
}
