// Licensed to the Dakicksoft
// See the LICENSE file in the project root for more information.

using System.Data;

namespace Rota.Application.Common.Interfaces;

public interface IExcelService
{
    Task<byte[]> CreateTemplateAsync(IEnumerable<string> fields, string sheetName = "Sheet1");

    Task<byte[]> ExportAsync<TData>(IEnumerable<TData> data
        , Dictionary<string, Func<TData, object?>> mappers
        , string sheetName = "Sheet1");

    Task<IEnumerable<TEntity>> ImportAsync<TEntity>(byte[] data
        , Dictionary<string, Func<DataRow, TEntity, object?>> mappers
        , string sheetName = "Sheet1");
}
