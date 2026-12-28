CREATE TABLE IF NOT EXISTS SecurableObjects (Id TEXT NOT NULL PRIMARY KEY, ObjectType INTEGER NOT NULL, ParentId TEXT NULL, SiteId TEXT NOT NULL, HasUniquePermissions INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS IX_SecurableObjects_ParentId ON SecurableObjects(ParentId);
