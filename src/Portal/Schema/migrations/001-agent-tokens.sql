-- For databases created before each Collector had its own token. New databases get this from init.sql.
-- Safe to run more than once. It stops with an error if two endpoints share a hostname: merge them first.
ALTER TABLE Endpoints ADD COLUMN IF NOT EXISTS TokenHash CHAR(64);
CREATE UNIQUE INDEX IF NOT EXISTS idx_endpoints_hostname ON Endpoints(LOWER(Hostname));
CREATE UNIQUE INDEX IF NOT EXISTS idx_endpoints_token_hash ON Endpoints(TokenHash);
