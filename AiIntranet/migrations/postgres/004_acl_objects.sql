CREATE TABLE IF NOT EXISTS SecurableObjects (Id UUID PRIMARY KEY, ObjectType INTEGER NOT NULL, ParentId UUID NULL, SiteId UUID NOT NULL, HasUniquePermissions BOOLEAN NOT NULL);
CREATE INDEX IF NOT EXISTS IX_SecurableObjects_ParentId ON SecurableObjects(ParentId);
