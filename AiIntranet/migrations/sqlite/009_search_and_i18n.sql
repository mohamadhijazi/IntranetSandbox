CREATE TABLE IF NOT EXISTS SearchDocuments (Id TEXT NOT NULL PRIMARY KEY, SiteId TEXT NOT NULL, PayloadJson TEXT NOT NULL, UpdatedUtc TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS IX_SearchDocuments_SiteId_UpdatedUtc ON SearchDocuments (SiteId, UpdatedUtc);
