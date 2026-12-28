CREATE TABLE IF NOT EXISTS Subsites (Id UUID PRIMARY KEY, SiteCollectionId UUID NOT NULL REFERENCES Sites(Id), ParentSubsiteId UUID NULL REFERENCES Subsites(Id), PayloadJson JSONB NOT NULL, CreatedUtc TIMESTAMPTZ NOT NULL);
CREATE INDEX IF NOT EXISTS IX_Subsites_SiteCollectionId ON Subsites(SiteCollectionId);
