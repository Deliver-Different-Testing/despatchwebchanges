namespace DespatchWeb.Models.Dto;

public sealed record JobCoordinates(decimal? Latitude, decimal? Longitude);

public sealed record JobRouteCoordinates(JobCoordinates Pickup, JobCoordinates Delivery);
