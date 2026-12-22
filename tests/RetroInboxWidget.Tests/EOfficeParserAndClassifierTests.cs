using RetroInboxWidget.Core.Services;
using Xunit;

namespace RetroInboxWidget.Tests;

public class EOfficeParserAndClassifierTests
{
    private const string SampleInboxHtml = """
        <table id="inbox" class="display table">
          <thead>
            <tr>
              <th>Tanggal Masuk</th>
              <th>Hal dan Nomor</th>
              <th>Pengirim</th>
              <th>Keterangan</th>
            </tr>
          </thead>
          <tbody>
            <tr class="odd">
              <td class="sorting_1"><span class="font-bold">22 Desember 2026</span>240000000000</td>
              <td><span class="font-bold">Koordinasi Magang di Taiwan Program 6+6 Bulan | <span class="text-info">22.12.18/UN32.5.3/TU/2026</span></span></td>
              <td><span class="font-bold">Wakil Dekan III FT</span></td>
              <td><a class="btn btn-success btn-xs File" href="https://eofficev2.um.ac.id//upload/surat_terkirim/sample1.pdf">File Surat</a></td>
            </tr>
            <tr class="even">
              <td class="sorting_1"><span class="font-bold">7 Desember 2026</span>240000000000</td>
              <td><span class="font-bold">Undangan Mengikuti Kegiatan Kuliah Tamu Internasional | <span class="text-info">7.12.50/UN32.IV/TU/2026</span></span></td>
              <td><span class="font-bold">Wakil Rektor IV</span></td>
              <td>
                <a class="btn btn-success btn-xs File" href="https://eofficev2.um.ac.id//upload/surat_terkirim/sample2.pdf">File Surat</a>
                <a class="btn btn-primary btn-xs" title="Lampiran Surat" href="https://eoffice.um.ac.id/upload/lampiran/att2.pdf">Lampiran</a>
              </td>
            </tr>
          </tbody>
        </table>
        """;

    [Fact]
    public void ParseFromHtml_ExtractsAllFieldsAndNormalizesDoubleSlash()
    {
        var items = EOfficeParser.ParseFromHtml(SampleInboxHtml);

        Assert.Equal(2, items.Count);

        var first = items[0];
        Assert.Equal("22 Desember 2026", first.DateText);
        Assert.Equal("240000000000", first.StudentNim);
        Assert.Equal("Koordinasi Magang di Taiwan Program 6+6 Bulan", first.Subject);
        Assert.Equal("22.12.18/UN32.5.3/TU/2026", first.LetterNumber);
        Assert.Equal("Wakil Dekan III FT", first.Sender);
        Assert.Equal("https://eofficev2.um.ac.id/upload/surat_terkirim/sample1.pdf", first.FileSuratUrl);
        Assert.Equal(string.Empty, first.LampiranUrl);
        Assert.NotNull(first.ParsedDate);

        var second = items[1];
        Assert.Equal("https://eoffice.um.ac.id/upload/lampiran/att2.pdf", second.LampiranUrl);
    }

    [Theory]
    [InlineData("22 Desember 2026", 2026, 12, 22)]
    [InlineData("9 Januari 2026", 2026, 1, 9)]
    [InlineData("17 Agustus 2025", 2025, 8, 17)]
    public void IndonesianDateParser_ParsesExpectedDates(string text, int year, int month, int day)
    {
        var parsed = IndonesianDateParser.Parse(text);
        Assert.NotNull(parsed);
        var local = parsed!.Value.ToLocalTime();
        Assert.Equal(year, local.Year);
        Assert.Equal(month, local.Month);
        Assert.Equal(day, local.Day);
    }

    [Fact]
    public void Classifier_TagsExpectedCategories()
    {
        var config = ConfigService.CreateDefaultFilters();
        var classifier = new EOfficeClassifier();
        var items = EOfficeParser.ParseFromHtml(SampleInboxHtml).ToList();

        classifier.ClassifyAll(items, config);

        Assert.Contains("Magang & Beasiswa", items[0].Categories);
        Assert.Contains("FT", items[0].Categories);
        Assert.True(classifier.ShouldNotify(items[0], config));

        Assert.Contains("Events & Undangan", items[1].Categories);
        Assert.True(classifier.ShouldNotify(items[1], config));
    }
}
