IF COL_LENGTH(N'dbo.T_Stock', N'StHidden') IS NULL
BEGIN
    ALTER TABLE dbo.T_Stock ADD StHidden nvarchar(1000) NULL;
END;
