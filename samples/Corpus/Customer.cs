using System;

namespace Corpus
{
    /// <summary>A project type the binding form binds to (a project data source).</summary>
    public class Customer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public decimal Balance { get; set; }

        public bool Active { get; set; }

        public DateTime Since { get; set; }
    }
}
