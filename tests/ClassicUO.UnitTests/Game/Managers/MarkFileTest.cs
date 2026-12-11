// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class MarkFileTest : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "markfile-" + Guid.NewGuid().ToString("N"));
        private readonly string _path;

        public MarkFileTest()
        {
            Directory.CreateDirectory(_dir);
            _path = Path.Combine(_dir, "marks.csv");
        }

        public void Dispose() => Directory.Delete(_dir, true);

        private MarkFile Open() => new(_path);

        [Fact]
        public void A_new_mark_is_appended_and_known_after()
        {
            MarkFile marks = Open();

            Assert.Equal(MapMarks.Outcome.New, marks.Note(10, 20, 1, "Spike trap", "#FF3B30", null, out _));
            Assert.Equal(MapMarks.Outcome.Known, marks.Note(10, 20, 1, "Spike trap", "#FF3B30", null, out _));
            Assert.Equal("10,20,1,Spike trap,dot,#FF3B30,3\n", File.ReadAllText(_path));
        }

        [Fact]
        public void A_rename_rewrites_only_its_own_line_and_keeps_that_line_s_own_icon_and_colour()
        {
            File.WriteAllText(_path, "# a note\n1,1,0,Old,star,#112233,5\n2,2,0,Other,dot,#445566,3\n");
            MarkFile marks = Open();

            Assert.Equal(MapMarks.Outcome.Renamed, marks.Note(1, 1, 0, "New", "#FFFFFF", null, out string old));

            Assert.Equal("Old", old);
            Assert.Equal("# a note\n1,1,0,New,star,#112233,5\n2,2,0,Other,dot,#445566,3\n", File.ReadAllText(_path));
        }

        [Fact]
        public void A_rename_does_not_lose_rows_that_arrived_in_the_file_since_it_was_read()
        {
            File.WriteAllText(_path, "1,1,0,Old,dot,#112233,3\n");
            MarkFile marks = Open();
            marks.Note(9, 9, 0, "Mine", "#000000", null, out _);

            // A sync merges another machine's rows in.
            File.AppendAllText(_path, "3,3,0,Theirs,dot,#778899,3\n");

            Assert.Equal(MapMarks.Outcome.Renamed, marks.Note(1, 1, 0, "New", "#000000", null, out _));

            string text = File.ReadAllText(_path);
            Assert.Contains("3,3,0,Theirs,dot,#778899,3\n", text);
            Assert.Contains("1,1,0,New,dot,#112233,3\n", text);
            Assert.Contains("9,9,0,Mine,dot,#000000,3\n", text);
        }

        [Fact]
        public void A_row_that_arrived_since_is_known_and_not_added_twice()
        {
            MarkFile marks = Open();
            marks.Note(9, 9, 0, "Mine", "#000000", null, out _);
            File.AppendAllText(_path, "3,3,0,Theirs,dot,#778899,3\n");

            Assert.Equal(MapMarks.Outcome.Known, marks.Note(3, 3, 0, "Theirs", "#000000", null, out _));
            Assert.Equal(2, File.ReadAllLines(_path).Length);
        }

        [Fact]
        public void An_append_does_not_glue_onto_a_last_line_with_no_newline()
        {
            File.WriteAllText(_path, "1,1,0,Old,dot,#112233,3");
            MarkFile marks = Open();

            marks.Note(2, 2, 0, "Next", "#000000", null, out _);

            Assert.Equal(new[] { "1,1,0,Old,dot,#112233,3", "2,2,0,Next,dot,#000000,3" }, File.ReadAllLines(_path));
        }

        [Fact]
        public void A_name_cannot_split_its_line()
        {
            MarkFile marks = Open();

            marks.Note(1, 1, 0, "Two,\nlines\r", "#000000", null, out _);

            Assert.Single(File.ReadAllLines(_path));
            Assert.Equal("1,1,0,Two  lines,dot,#000000,3\n", File.ReadAllText(_path));
        }

        [Fact]
        public void Two_tagged_marks_on_one_tile_are_two_marks_not_a_rename()
        {
            MarkFile marks = Open();

            Assert.Equal(MapMarks.Outcome.New, marks.Note(5, 5, 1, "Treasure 3 #4001AAAA", "#FFD23F", "#4001AAAA", out _));
            Assert.Equal(MapMarks.Outcome.New, marks.Note(5, 5, 1, "Treasure 4 #4001BBBB", "#FFD23F", "#4001BBBB", out _));
            Assert.Equal(MapMarks.Outcome.Renamed, marks.Note(5, 5, 1, "Treasure 3 dug #4001AAAA", "#FFD23F", "#4001AAAA", out string old));

            Assert.Equal("Treasure 3 #4001AAAA", old);
            Assert.Equal(
                new[] { "5,5,1,Treasure 3 dug #4001AAAA,dot,#FFD23F,3", "5,5,1,Treasure 4 #4001BBBB,dot,#FFD23F,3" },
                File.ReadAllLines(_path));
        }

        [Fact]
        public void Version_changes_with_the_marks()
        {
            MarkFile marks = Open();
            marks.Refresh(true);
            int empty = marks.Version;

            marks.Note(1, 1, 0, "A", "#000000", null, out _);
            int one = marks.Version;
            marks.Note(1, 1, 0, "A", "#000000", null, out _);

            Assert.NotEqual(empty, one);
            Assert.Equal(one, marks.Version);
            Assert.True(marks.FindTagged("A", out int x, out _, out _, out string name));
            Assert.Equal((1, "A"), (x, name));
        }

        [Fact]
        public void A_rare_creature_is_found_near_its_spawner()
        {
            File.WriteAllText(_path, "100,100,0,Rare cat,dot,#000000,3\n");
            MarkFile marks = Open();

            Assert.True(marks.HasNear("rare", 105, 96, 0, 6));
            Assert.False(marks.HasNear("rare", 120, 100, 0, 6));
            Assert.False(marks.HasNear("rare", 100, 100, 1, 6));
        }
    }
}
