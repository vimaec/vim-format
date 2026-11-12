using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vim.Util;

namespace Vim.Format
{
    public class SerializableHeader
    {
        public static readonly SerializableVersion CurrentVimFormatVersion = VimFormatVersion.Current;
        
        public const string FormatVersionField = "vim";
        public const string IdField = "id";
        public const string RevisionField = "revision";
        public const string GeneratorField = "generator";
        public const string CreationDateField = "created";
        public const string SchemaField = "schema";
        public const string BuildField = "build"; // optional

        /// <summary>
        /// Optional: how the materials were exported. Absent = the default (Revit's Graphics / shaded colours).
        /// "realistic" = the Material table also carries each material's render appearance (AppearanceColor, Metalness,
        /// Reflectivity, Glossiness and Transparency from the appearance).
        /// "realistic+textures" = as "realistic", plus the texture images in the assets and one texture coordinate per
        /// vertex (g3d:vertex:uv) with the texture's size, offset and rotation already applied (image coordinates).
        /// </summary>
        public const string MaterialsField = "materials";
        public const string MaterialsRealistic = "realistic";
        public const string MaterialsRealisticWithTextures = "realistic+textures";

        public const char Separator = '=';
        public const char EndOfLineChar = '\n';
        public const string EndOfLineString = "\n";
        public const string PersistingIdSeparator = "::";
        public const string DummyPersistingIdPrefix = "unknown_";

        public static readonly string[] RequiredFields =
        {
            FormatVersionField,
            IdField,
            RevisionField,
            GeneratorField,
            CreationDateField,
            SchemaField,
        };

        public readonly SerializableVersion FileFormatVersion;
        public readonly Guid Id;
        public readonly Guid Revision;
        public readonly string Generator;
        public readonly DateTime CreationDate; // NOTE: should be parsed and written using the Invariant culture.
        public readonly SerializableVersion Schema;
        public readonly IReadOnlyDictionary<string, string> Values; // Optional values.

        /// <summary>
        /// Private constructor
        /// </summary>
        private SerializableHeader(
            SerializableVersion fileFormatVersion,
            Guid id,
            Guid revision,
            string generator,
            DateTime creationDate,
            SerializableVersion schema,
            IReadOnlyDictionary<string, string> values)
        {
            FileFormatVersion = fileFormatVersion;
            Id = id;
            Revision = revision;
            Generator = generator;
            CreationDate = creationDate;
            Schema = schema;
            Values = values;
        }

        /// <summary>
        /// Returns a new dictionary containing optional values. Applied upon serialization.
        /// </summary>
        private static IReadOnlyDictionary<string, string> AddOptionalValues(
            IReadOnlyDictionary<string, string> dictionary,
            string versionString)
        {
            var d = dictionary.ToDictionary(
                kv => kv.Key,
                kv => kv.Value);

            d.AddIfNotPresent(BuildField, versionString);

            return d;
        }

        /// <summary>
        /// Constructor used during serialization of a new VIM.
        /// </summary>
        public SerializableHeader(string generator, SerializableVersion schema, string versionString, IReadOnlyDictionary<string, string> values = null)
            : this(
            CurrentVimFormatVersion,
            Guid.NewGuid(),
            Guid.NewGuid(),
            generator,
            DateTime.UtcNow,
            schema,
            AddOptionalValues(values ?? new Dictionary<string, string>(), versionString))
        { }

        /// <summary>
        /// A header for a new revision of an existing VIM file (for example a patched file): the Id is kept for
        /// continuity, the Revision and the creation date are new (see <see cref="PersistingId"/>). The optional values
        /// of the prior header are kept; <paramref name="values"/> are added or replace them.
        /// </summary>
        public static SerializableHeader CreateRevisionOf(
            SerializableHeader prior,
            string generator,
            SerializableVersion schema,
            IReadOnlyDictionary<string, string> values = null)
        {
            var d = prior.Values?.ToDictionary(kv => kv.Key, kv => kv.Value) ?? new Dictionary<string, string>();
            if (values != null)
                foreach (var kv in values)
                    d[kv.Key] = kv.Value;

            return new SerializableHeader(
                CurrentVimFormatVersion,
                prior.Id == Guid.Empty ? Guid.NewGuid() : prior.Id,
                Guid.NewGuid(),
                generator,
                DateTime.UtcNow,
                schema ?? prior.Schema,
                d);
        }

        /// <summary>
        /// Parses the input. Throws exceptions if the input does not define a correctly formatted header.
        /// </summary>
        /// <exception cref="VimHeaderTokenizationException"></exception>
        /// <exception cref="VimHeaderDuplicateFieldException"></exception>
        /// <exception cref="VimHeaderFieldParsingException"></exception>
        /// <exception cref="VimHeaderRequiredFieldsNotFoundException"></exception>
        public static SerializableHeader Parse(string input)
        {
            var lines = input.Split(EndOfLineChar)
                .Where(str => !string.IsNullOrEmpty(str));

            SerializableVersion fileFormatVersion = null;
            Guid? id = null;
            Guid? revision = null;
            string generator = null;
            DateTime? creationDate = null;
            SerializableVersion schema = null;
            var values = new Dictionary<string, string>();

            var requiredSet = new HashSet<string>(RequiredFields);

            foreach (var line in lines)
            {
                var tokens = line.Split(Separator);
                var numTokens = tokens.Length;
                
                // skip empty lines.
                if (numTokens == 0)
                    continue;

                if (numTokens != 2)
                    throw new VimHeaderTokenizationException(line, numTokens);

                var fieldName = tokens[0];
                var fieldValue = tokens[1];

                requiredSet.Remove(fieldName);

                switch (fieldName)
                {
                    case FormatVersionField:
                        {
                            if (fileFormatVersion != null)
                                throw new VimHeaderDuplicateFieldException(fieldName);

                            if (!SerializableVersion.TryParse(fieldValue, out fileFormatVersion))
                                throw new VimHeaderFieldParsingException(fieldName, fieldValue);

                            break;
                        }
                    case IdField:
                        {
                            if (id != null)
                                throw new VimHeaderDuplicateFieldException(fieldName);

                            if (!Guid.TryParse(fieldValue, out var result))
                                throw new VimHeaderFieldParsingException(fieldName, fieldValue);

                            id = result;

                            break;
                        }
                    case RevisionField:
                        {
                            if (revision != null)
                                throw new VimHeaderDuplicateFieldException(fieldName);

                            if (!Guid.TryParse(fieldValue, out var result))
                                throw new VimHeaderFieldParsingException(fieldName, fieldValue);

                            revision = result;

                            break;
                        }
                    case GeneratorField:
                        {
                            if (generator != null)
                                throw new VimHeaderDuplicateFieldException(fieldName);

                            generator = fieldValue;

                            break;
                        }
                    case CreationDateField:
                        {
                            if (creationDate != null)
                                throw new VimHeaderDuplicateFieldException(fieldName);

                            try
                            {
                                var parsed = DateTime.Parse(fieldValue, CultureInfo.InvariantCulture);
                                creationDate = parsed;
                            }
                            catch
                            {
                                throw new VimHeaderFieldParsingException(fieldName, fieldValue);
                            }

                            break;
                        }
                    case SchemaField:
                        {
                            if (schema != null)
                                throw new VimHeaderDuplicateFieldException(fieldName);

                            if (!SerializableVersion.TryParse(fieldValue, out schema))
                                throw new VimHeaderFieldParsingException(fieldName, fieldValue);

                            break;
                        }
                    default:
                        // An unknown value; add it to the values dictionary.
                        values.TryAdd(fieldName, fieldValue);
                        break;
                }
            }

            // Ensure all required fields have been accounted for.
            if (requiredSet.Count > 0)
                throw new VimHeaderRequiredFieldsNotFoundException(requiredSet.ToArray());

            return new SerializableHeader(
                fileFormatVersion,
                id ?? Guid.Empty,
                revision ?? Guid.Empty,
                generator,
                creationDate ?? default,
                schema,
                values);
        }

        /// <summary>
        /// Returns the string representation of the VIM header.
        /// </summary>
        public override string ToString()
        {
            var fields = new List<(string Key, string Value)>
            {
                (FormatVersionField, FileFormatVersion.ToString()),
                (IdField, Id.ToString()),
                (RevisionField, Revision.ToString()),
                (GeneratorField, Generator),
                (CreationDateField, CreationDate.ToString(CultureInfo.InvariantCulture)),
                (SchemaField, Schema.ToString()),
            };

            foreach (var (k, v) in Values)
                fields.Add((k, v));

            return string.Join(EndOfLineString, fields.Select(f => $"{f.Key}{Separator}{f.Value}"));
        }

        public override bool Equals(object obj)
            => obj is SerializableHeader other && ToString() == other.ToString();

        public override int GetHashCode()
            => ToString().GetHashCode();

        public static string CreatePersistingId(Guid id, Guid revision)
            => string.Join(PersistingIdSeparator, id.ToString(), revision.ToString());

        /// <summary>
        /// Used to generate an unknown persistence ID to avoid id collisions with other unknown references.
        /// </summary>
        public static string CreateDummyPersistingId()
            => string.Join(PersistingIdSeparator, $"{DummyPersistingIdPrefix}{Guid.NewGuid()}", $"{DummyPersistingIdPrefix}{Guid.NewGuid()}");

        /// <summary>
        /// The PersistingId is the combination of the Id and the Revision values.<br/>
        /// This value is used to persist a reference to this VIM file.<br/>
        /// <br/>
        /// When a VIM file is updated, the relevant Guids may evolve in either of the following ways:
        /// <list type="bullet">
        /// <item>The Id and the Revision are both completely regenerated.</item>
        /// <item>The Id is preserved for continuity, and the Revision is regenerated.</item>
        /// </list>
        /// </summary>
        public string PersistingId
            => CreatePersistingId(Id, Revision);
    }
}
