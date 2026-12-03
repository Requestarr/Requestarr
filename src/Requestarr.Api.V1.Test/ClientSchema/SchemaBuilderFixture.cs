using System.Collections.Generic;
using System.Text.Json;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.Localization;
using Requestarr.Http.ClientSchema;
using Requestarr.Test.Common;

namespace Requestarr.Api.V1.Test.ClientSchema
{
    [TestFixture]
    public class SchemaBuilderFixture : TestBase
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<ILocalizationService>()
                .Setup(s => s.GetLocalizedString(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
                .Returns<string, Dictionary<string, object>>((s, d) => s);

            SchemaBuilder.Initialize(Mocker.Container);
        }

        [Test]
        public void should_return_field_for_every_property()
        {
            var schema = SchemaBuilder.ToSchema(new TestModel());
            schema.Should().HaveCount(2);
        }

        [Test]
        public void schema_should_have_proper_fields()
        {
            var model = new TestModel
            {
                FirstName = "Bob",
                LastName = "Poop"
            };

            var schema = SchemaBuilder.ToSchema(model);

            schema.Should().Contain(c => c.Order == 1 && c.Name == "lastName" && c.Label == "Last Name" && c.HelpText == "Your Last Name" && c.HelpTextWarning == "Mandatory Last Name" && (string)c.Value == "Poop");
            schema.Should().Contain(c => c.Order == 0 && c.Name == "firstName" && c.Label == "First Name" && c.HelpText == "Your First Name" && c.HelpTextWarning == "Mandatory First Name" && (string)c.Value == "Bob");
        }

        [Test]
        public void schema_should_have_nested_fields()
        {
            var model = new NestedTestModel
            {
                Name =
                {
                    FirstName = "Bob",
                    LastName = "Poop"
                }
            };

            var schema = SchemaBuilder.ToSchema(model);

            schema.Should().Contain(c => c.Order == 0 && c.Name == "name.firstName" && c.Label == "First Name" && c.HelpText == "Your First Name" && c.HelpTextWarning == "Mandatory First Name" && (string)c.Value == "Bob");
            schema.Should().Contain(c => c.Order == 1 && c.Name == "name.lastName" && c.Label == "Last Name" && c.HelpText == "Your Last Name" && c.HelpTextWarning == "Mandatory Last Name" && (string)c.Value == "Poop");
            schema.Should().Contain(c => c.Order == 2 && c.Name == "quote" && c.Label == "Quote" && c.HelpText == "Your Favorite Quote");
        }

        [Test]
        public void a_list_of_objects_is_one_field_read_back_from_its_json()
        {
            var model = new ListTestModel { Rows = new List<TestRow> { new() { Key = "1", Kind = TestKind.Second } } };

            var field = SchemaBuilder.ToSchema(model).Should().ContainSingle().Which;
            field.Name.Should().Be("rows");

            field.Value = JsonDocument.Parse("[{\"key\":\"2\",\"kind\":\"first\"}]").RootElement;
            var read = (ListTestModel)SchemaBuilder.ReadFromSchema(new List<Field> { field }, typeof(ListTestModel), model);

            read.Rows.Should().BeEquivalentTo(new[] { new TestRow { Key = "2", Kind = TestKind.First } });
        }
    }

    public enum TestKind
    {
        First = 1,
        Second = 2
    }

    public class TestRow
    {
        public string Key { get; set; }

        public TestKind? Kind { get; set; }
    }

    public class ListTestModel
    {
        [FieldDefinition(0, Label = "Rows", Hidden = HiddenType.Hidden)]
        public List<TestRow> Rows { get; set; } = new();
    }

    public class TestModel
    {
        [FieldDefinition(0, Label = "First Name", HelpText = "Your First Name", HelpTextWarning = "Mandatory First Name")]
        public string FirstName { get; set; }

        [FieldDefinition(1, Label = "Last Name", HelpText = "Your Last Name", HelpTextWarning = "Mandatory Last Name")]
        public string LastName { get; set; }

        public string Other { get; set; }
    }

    public class NestedTestModel
    {
        [FieldDefinition(0)]
        public TestModel Name { get; set; } = new TestModel();

        [FieldDefinition(1, Label = "Quote", HelpText = "Your Favorite Quote")]
        public string Quote { get; set; }
    }
}
