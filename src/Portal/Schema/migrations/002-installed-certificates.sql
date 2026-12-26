-- For databases created before certificate origins were recorded. New databases get this from init.sql.
-- Safe to run more than once. Collectors fill the table within an hour, or when they restart.
CREATE TABLE IF NOT EXISTS InstalledCertificates (
    EndpointId UUID NOT NULL REFERENCES Endpoints(Id) ON DELETE CASCADE,
    Store VARCHAR(255) NOT NULL,
    Thumbprint VARCHAR(128) NOT NULL,
    Subject TEXT NOT NULL,
    IssuerDN TEXT NOT NULL,
    NotAfter TIMESTAMP WITH TIME ZONE NOT NULL,
    IssuerType VARCHAR(32) NOT NULL,
    InstallMethod VARCHAR(32) NOT NULL,
    IsUnrecognizedRoot BOOLEAN NOT NULL,
    LastSeen TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (EndpointId, Store, Thumbprint)
);
