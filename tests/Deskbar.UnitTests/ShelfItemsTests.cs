using Windows.Storage;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class ShelfItemsTests
{
    [Fact]
    public async Task AddingSelectedFolderKeepsOneReferenceAlongsideFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), "DeskbarShelfTest-" + Guid.NewGuid().ToString("N"));
        var filePath = Path.Combine(directory, "sample.txt");
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(filePath, "test");
            var folder = await StorageFolder.GetFolderFromPathAsync(directory);
            var file = await StorageFile.GetFileFromPathAsync(filePath);
            var shelf = new List<IStorageItem>();

            Assert.Equal(2, IslandWindow.AddUniqueShelfItems(shelf, [folder, file, folder]));
            Assert.Equal(0, IslandWindow.AddUniqueShelfItems(shelf, [folder]));
            Assert.Equal([folder.Path, file.Path], shelf.Select(item => item.Path));
            Assert.True(Directory.Exists(directory));
            Assert.Equal("test", await File.ReadAllTextAsync(filePath));
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
            Directory.Delete(directory);
        }
    }
}
