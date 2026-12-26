-- For databases created before expiry reminders. New databases get this from init.sql. Safe to run more than once.
CREATE TABLE IF NOT EXISTS ExpiryNotifications (
    Thumbprint VARCHAR(128) NOT NULL,
    Reminder INT NOT NULL, -- days before the end date; 0 means expired
    Channel VARCHAR(32) NOT NULL,
    SentAt TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (Channel, Thumbprint, Reminder)
);
