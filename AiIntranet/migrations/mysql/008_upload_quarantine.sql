CREATE TABLE IF NOT EXISTS UploadQuarantineChunks (UploadId CHAR(36) NOT NULL, ChunkIndex INT NOT NULL, Data LONGBLOB NOT NULL, PRIMARY KEY (UploadId, ChunkIndex));
