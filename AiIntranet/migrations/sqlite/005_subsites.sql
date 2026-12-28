CREATE TABLE IF NOT EXISTS Subsites (Id TEXT NOT NULL PRIMARY KEY, SiteCollectionId TEXT NOT NULL, ParentSubsiteId TEXT NULL, PayloadJson TEXT NOT NULL, CreatedUtc TEXT NOT NULL, FOREIGN KEY (SiteCollectionId) REFERENCES Sites(Id), FOREIGN KEY (ParentSubsiteId) REFERENCES Subsites(Id));
CREATE INDEX IF NOT EXISTS IX_Subsites_SiteCollectionId ON Subsites(SiteCollectionId);
