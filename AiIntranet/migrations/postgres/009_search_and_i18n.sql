CREATE TABLE IF NOT EXISTS SearchDocuments (Id UUID NOT NULL PRIMARY KEY, SiteId UUID NOT NULL, PayloadJson TEXT NOT NULL, UpdatedUtc TIMESTAMPTZ NOT NULL);
CREATE INDEX IF NOT EXISTS IX_SearchDocuments_SiteId_UpdatedUtc ON SearchDocuments (SiteId, UpdatedUtc);
