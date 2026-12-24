using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// Add services
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Submitting to ADCS (CERTCLILib.CCertRequest, over DCOM) is not implemented yet. Say so, rather than
// return a certificate that no CA issued. The contract once it is:
//   200 { certificateBase64 }  the issued certificate, DER in Base64
//   422                        the CA denied the request
app.MapPost("/api/adcs/submit", ([FromBody] SubmitRequest request) =>
    Results.Problem(
        statusCode: StatusCodes.Status501NotImplemented,
        title: "ADCS submission is not implemented. No certificate was issued."));

app.Run();

internal sealed record SubmitRequest(string Csr, string Template, string CaConfig);
