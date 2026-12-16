-- nvarchar(max) keys cannot lead an index; narrow the server-side keyset sort to one tenant and
-- state, and to one endpoint hash when supplied. No existing receipts are rewritten.
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.IngestionReceipt') AND name = N'IX_IngestionReceipt_StateEndpoint')
    CREATE NONCLUSTERED INDEX IX_IngestionReceipt_StateEndpoint
        ON dbo.IngestionReceipt (TenantId, State, SourceEndpointHash);

-- SQL string comparisons pad with spaces even under BIN2, and binary comparisons pad with
-- zero bytes. Encode every raw UTF-16 code unit as 0x01 followed by its big-endian bytes.
-- The marker makes a proper prefix strictly smaller than any extension, including U+0000.
-- A raw-byte input also avoids any collation-dependent surrogate processing.
IF OBJECT_ID(N'dbo.ReceiptOrdinalKey', N'FN') IS NULL
    EXEC(N'
        CREATE FUNCTION dbo.ReceiptOrdinalKey(@text nvarchar(max))
        RETURNS varbinary(max)
        WITH SCHEMABINDING, RETURNS NULL ON NULL INPUT
        AS
        BEGIN
            DECLARE @bytes varbinary(max) = CONVERT(varbinary(max), @text);
            DECLARE @key varbinary(max) = 0x;
            DECLARE @offset bigint = 1;
            DECLARE @length bigint = DATALENGTH(@bytes);
            WHILE @offset < @length
            BEGIN
                SET @key = @key + 0x01 + SUBSTRING(@bytes, @offset + 1, 1) + SUBSTRING(@bytes, @offset, 1);
                SET @offset += 2;
            END;
            RETURN @key;
        END;
    ');
